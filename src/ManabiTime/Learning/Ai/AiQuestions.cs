using System.Net.Http;

namespace ManabiTime.Learning.Ai;

internal enum AiAvailability
{
    NotConfigured,
    Checking,
    // Could not be confirmed (offline, busy, ...); AI questions are still tried and fall back to math.
    Unverified,
    Available,
    // The key or the settings are wrong; AI questions are disabled until a parent fixes them.
    Invalid
}

internal static class AiHttp
{
    // Shared for the app's lifetime; each request sets its own timeout.
    public static HttpClient Client { get; } = new() { Timeout = Timeout.InfiniteTimeSpan };
}

internal sealed record AiStatus(AiAvailability Availability, string Message)
{
    public static AiStatus NotConfigured { get; } =
        new(AiAvailability.NotConfigured, "接続設定（エンドポイント・デプロイ名・APIキー）が登録されていません。");

    public static AiStatus Checking { get; } = new(AiAvailability.Checking, "接続を確認しています…");

    public static AiStatus Available { get; } = new(AiAvailability.Available, "利用できます。");

    public bool CanUse => Availability is AiAvailability.Checking or AiAvailability.Unverified or AiAvailability.Available;

    public static AiStatus FromFailure(AiException ex) => ex.Failure switch
    {
        AiFailure.Unauthorized => new(AiAvailability.Invalid, "APIキーが正しくないか、権限がありません。"),
        AiFailure.NotFound => new(AiAvailability.Invalid, "エンドポイントまたはデプロイ名が見つかりません。"),
        AiFailure.BadRequest => new(AiAvailability.Invalid, "要求が受け付けられませんでした。デプロイしたモデルを確認してください。"),
        AiFailure.RateLimited => new(AiAvailability.Unverified, "混み合っているため確認できませんでした。あとでもう一度試します。"),
        AiFailure.Network => new(AiAvailability.Unverified, "接続できませんでした。あとでもう一度試します。"),
        _ => new(AiAvailability.Unverified, "一時的なエラーで確認できませんでした。あとでもう一度試します。")
    };

    public static async Task<AiStatus> CheckAsync(AiConnection? connection, HttpClient http, CancellationToken cancellationToken)
    {
        if (connection is null)
        {
            return NotConfigured;
        }

        try
        {
            await new AzureOpenAiClient(http, connection).CheckAsync(cancellationToken).ConfigureAwait(false);
            return Available;
        }
        catch (AiException ex)
        {
            return FromFailure(ex);
        }
    }
}

// Creates the questions for one learning session. AI questions that cannot be generated or validated
// are replaced by math questions worth the same number of "問", so the child can always finish.
internal sealed class QuestionGenerator
{
    private const int MaxAttempts = 2;
    private const int MaxRepairs = 2;

    private static readonly string[] StoryThemes =
    [
        "動物の友だち", "雨の日のできごと", "はじめてのおつかい", "公園での遊び", "畑で野菜を育てる",
        "なくしたものをさがす", "きょうだいのやりとり", "運動会", "海や川での遊び", "雪の日",
        "家のお手伝い", "友だちとのけんかと仲直り", "ふしぎな生き物との出会い", "夏まつり", "図書館での発見"
    ];

    private static readonly string[] ExpositoryThemes =
    [
        "こん虫の体のつくり", "動物の赤ちゃんの育ち方", "植物のたねと芽", "雲と天気", "季節による自然の変化",
        "はたらく自動車", "むかしの道具とくらし", "パンができるまで", "海の生き物のくらし", "鳥のくちばしの形",
        "月の形の変化", "水のすがたの変化", "ダンゴムシのくらし", "身近なリサイクル", "日本の季節の行事"
    ];

    private readonly int level;
    private readonly AzureOpenAiClient? client;
    private readonly Random random;
    private readonly CancellationToken cancellationToken;
    private readonly Action<AiException>? onFailure;
    private readonly Action? onSuccess;
    private readonly SemaphoreSlim concurrency = new(2);
    private readonly Queue<char> kanjiTargets = new();
    private readonly Dictionary<QuestionKind, Queue<string>> themes = [];
    private volatile bool disabled;

    public QuestionGenerator(
        int level,
        AzureOpenAiClient? client,
        Random random,
        CancellationToken cancellationToken,
        Action<AiException>? onFailure = null,
        Action? onSuccess = null)
    {
        this.level = level;
        this.client = client;
        this.random = random;
        this.cancellationToken = cancellationToken;
        this.onFailure = onFailure;
        this.onSuccess = onSuccess;
    }

    public bool AiEnabled => client is not null && !disabled;

    // Must be called from one thread (the UI thread); the AI request itself runs in the background.
    public Task<LearningUnit> CreateAsync(PlannedUnit plan)
    {
        var unitRandom = new Random(random.Next());
        if (!plan.Kind.IsAiGenerated() || !AiEnabled)
        {
            return Task.FromResult(MathQuestions.CreateUnit(level, plan.CountValue, unitRandom));
        }

        if (plan.Kind == QuestionKind.Kanji)
        {
            char target = NextKanji();
            KanjiQuestionType type = random.Next(2) == 0 ? KanjiQuestionType.Reading : KanjiQuestionType.Writing;
            return GenerateAsync(plan, unitRandom,
                JapaneseQuestionFactory.CreateKanjiRequest(level, target, type),
                json => JapaneseQuestionFactory.ParseKanji(json, level, target, type, unitRandom));
        }

        return GenerateAsync(plan, unitRandom,
            JapaneseQuestionFactory.CreateReadingRequest(level, plan.Kind, plan.SubQuestions, NextTheme(plan.Kind)),
            json => JapaneseQuestionFactory.ParseReading(json, level, plan.Kind, plan.SubQuestions, unitRandom));
    }

    private async Task<LearningUnit> GenerateAsync(
        PlannedUnit plan, Random unitRandom, AiQuestionRequest request, Func<string, LearningUnit> parse)
    {
        AiException? lastFailure = null;
        try
        {
            await concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                for (int attempt = 0; attempt < MaxAttempts && AiEnabled; attempt++)
                {
                    // One fresh generation, then a few chances for the model to repair its latest answer.
                    AiQuestionRequest current = request;
                    for (int round = 0; round <= MaxRepairs && AiEnabled; round++)
                    {
                        string json;
                        try
                        {
                            json = await client!.GetJsonAsync(current, cancellationToken).ConfigureAwait(false);
                        }
                        catch (AiException ex)
                        {
                            lastFailure = ex;
                            if (ex.IsConfigurationProblem)
                            {
                                disabled = true;
                            }

                            break;
                        }

                        try
                        {
                            LearningUnit unit = parse(json);
                            onSuccess?.Invoke();
                            return unit;
                        }
                        catch (QuestionValidationException ex)
                        {
                            current = JapaneseQuestionFactory.CreateRepairRequest(request, json, ex.Message);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            // An unexpected response shape must not stop the child; regenerate from scratch.
                            break;
                        }
                    }
                }
            }
            finally
            {
                concurrency.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }

        if (lastFailure is not null)
        {
            onFailure?.Invoke(lastFailure);
        }

        return MathQuestions.CreateUnit(level, plan.CountValue, unitRandom);
    }

    private char NextKanji()
    {
        if (kanjiTargets.Count == 0)
        {
            char[] kanji = KanjiCurriculum.NewKanji(level).ToCharArray();
            random.Shuffle(kanji);
            foreach (char c in kanji)
            {
                kanjiTargets.Enqueue(c);
            }
        }

        return kanjiTargets.Dequeue();
    }

    private string NextTheme(QuestionKind kind)
    {
        if (!themes.TryGetValue(kind, out Queue<string>? queue) || queue.Count == 0)
        {
            string[] list = (kind == QuestionKind.StoryReading ? StoryThemes : ExpositoryThemes).ToArray();
            random.Shuffle(list);
            queue = new Queue<string>(list);
            themes[kind] = queue;
        }

        return queue.Dequeue();
    }
}
