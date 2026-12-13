using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using ManabiTime.Text;

namespace ManabiTime.Learning.Ai;

internal enum KanjiQuestionType
{
    Reading,
    Writing
}

// The prompt and JSON schema for one generation request.
internal sealed record AiQuestionRequest(string SystemPrompt, string UserPrompt, string SchemaName, JsonObject Schema);

internal sealed class QuestionValidationException(string message) : Exception(message);

// Builds prompts for Azure OpenAI and turns its JSON answers into questions the child can see.
// The model annotates every kanji word with furigana; the app then removes furigana from kanji the child
// has already learned and rejects text that shows unlearned kanji without furigana.
internal static partial class JapaneseQuestionFactory
{
    public const int ChoiceCount = 4;

    private const string CommonRules = """
        あなたは日本の小学生向けの国語の問題を作る、経験豊富な教材作成者です。
        子どもが安心して読める内容にし、暴力・恐怖・差別・病気・死・実在の人物や商品名・宗教や政治の話題は扱いません。
        事実を説明するときは、子ども向けの図鑑に書いてあるような確かなことだけを書きます。
        正解はかならず1つに決まり、ほかの選択肢ははっきりまちがいだと言えるようにします。

        表記のルール（かならず守ること）:
        - 漢字をふくむ語には、すべて [漢字|よみ] の形でひらがなのふりがなをつける。例: [学校|がっこう]へ[行|い]く。
        - ふりがなは語ごとにつけ、送りがなはかっこの外に書く。例: [食|た]べる、[楽|たの]しい。
        - 半角の [ ] | と《 》は、このルールと指示された使い方以外では使わない。
        - 使ってよい漢字は「使える漢字」の一覧にあるものだけ。それ以外の言葉はひらがなかカタカナで書く。
        - 数字は算用数字（1, 2, 3）で書く。
        """;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static AiQuestionRequest CreateKanjiRequest(int level, char target, KanjiQuestionType type)
    {
        string task = type == KanjiQuestionType.Reading
            ? $"""
              漢字の「読み」の問題を1問作ってください。
              - 「{target}」をふくむ、{DifficultyLevel.GradeName(level)}がよく使う言葉を1つ選び、その言葉を使った短い文（15〜30字）を sentence に書く。
              - 問題にする言葉は《 》でかこみ、《 》の中にはふりがなをつけない。例: 《[山|やま]》ではなく《山》と書く。
              - choices には、その言葉の読みをひらがなで4つ書く（正しい読み1つと、まちがえやすい読み3つ）。
              - answer_index には正しい読みの位置（0〜3）を書く。
              """
            : $"""
              漢字の「書き」の問題を1問作ってください。
              - 「{target}」をふくむ、{DifficultyLevel.GradeName(level)}がよく使う言葉を1つ選び、その言葉を使った短い文（15〜30字）を sentence に書く。
              - 問題にする言葉は、文の中ではひらがなで書いて《 》でかこむ。例: 《やま》にのぼる。
              - choices には、その言葉の書き方を4つ書く（正しい書き方1つと、形や読みがにている漢字を使ったまちがい3つ）。choices にはふりがなをつけない。
              - choices に使う漢字も「使える漢字」の一覧にあるものだけにする。
              - answer_index には正しい書き方の位置（0〜3）を書く。
              """;

        return new AiQuestionRequest(
            CommonRules,
            $"""
            対象: {DifficultyLevel.GradeName(level)}
            使える漢字: {KanjiCurriculum.LearnedKanji(level)}

            {task}
            """,
            "kanji_question",
            ObjectSchema(
                ("sentence", StringSchema()),
                ("choices", ArraySchema(StringSchema())),
                ("answer_index", IntegerSchema())));
    }

    public static AiQuestionRequest CreateReadingRequest(int level, QuestionKind kind, int questionCount, string theme)
    {
        if (!kind.IsReading())
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        (int min, int max) = PassageLength(level);
        string genre = kind == QuestionKind.StoryReading
            ? """
              オリジナルの短い物語を書いてください。登場人物の気持ちや行動、場面のようすが読み取れるようにします。
              設問は「だれが」「どうしたか」「なぜそうしたか」「どんな気持ちか」「できごとの順番」などから選びます。
              """
            : """
              オリジナルの短い説明文を書いてください。1つのことがらについて、理由や順序、具体的な例を使ってわかりやすく説明します。
              設問は「何について説明しているか」「理由」「順序」「例として挙げられていること」などから選びます。
              """;

        return new AiQuestionRequest(
            CommonRules,
            $"""
            対象: {DifficultyLevel.GradeName(level)}
            使える漢字: {KanjiCurriculum.LearnedKanji(level)}
            題材: {theme}

            {genre}
            - title に題名、passage に本文を書く。本文はふりがなを数えずに{min}〜{max}字。段落の区切りには改行を使う。
            - {DifficultyLevel.GradeName(level)}が一人で読める言葉と文の長さにする。
            - questions に、本文を読めば答えがわかる設問をちょうど{questionCount}問書く。
            - 各設問の choices に答えを4つ書き、answer_index に正しい答えの位置（0〜3）を書く。
            - 各設問の evidence には、答えの根拠になる本文の一部を、ふりがなの [ ] | を外してそのまま書き写す。
            """,
            "reading_passage",
            ObjectSchema(
                ("title", StringSchema()),
                ("passage", StringSchema()),
                ("questions", ArraySchema(ObjectSchema(
                    ("question", StringSchema()),
                    ("choices", ArraySchema(StringSchema())),
                    ("answer_index", IntegerSchema()),
                    ("evidence", StringSchema()))))));
    }

    public static LearningUnit ParseKanji(string json, int level, char target, KanjiQuestionType type, Random random)
    {
        KanjiResponse response = Deserialize<KanjiResponse>(json);
        IReadOnlyList<string> choices = ValidateChoices(response.Choices, response.AnswerIndex);
        string sentence = Require(response.Sentence, "sentence");

        Match focus = FocusPattern().Match(sentence);
        if (!focus.Success || FocusPattern().Matches(sentence).Count != 1)
        {
            throw new QuestionValidationException("The sentence must contain exactly one 《》 focus.");
        }

        string focusText = FuriganaParser.ToPlainText(focus.Groups[1].Value);
        string correct = choices[response.AnswerIndex];
        if (type == KanjiQuestionType.Reading)
        {
            if (!focusText.Contains(target) || focusText.Any(c => KanjiCurriculum.IsKanji(c) && !KanjiCurriculum.IsLearned(c, level)))
            {
                throw new QuestionValidationException("The focus must contain the target kanji and only learned kanji.");
            }

            if (!choices.All(IsKana))
            {
                throw new QuestionValidationException("Reading choices must be kana.");
            }
        }
        else
        {
            if (!focusText.All(IsKana) || !correct.Contains(target))
            {
                throw new QuestionValidationException("The focus must be kana and the answer must contain the target kanji.");
            }

            if (choices.Any(choice => choice.Contains('[') || choice.Any(c => KanjiCurriculum.IsKanji(c) && !KanjiCurriculum.IsLearned(c, level))))
            {
                throw new QuestionValidationException("Writing choices must use learned kanji without furigana.");
            }
        }

        // The focus is shown without furigana so the reading is not given away.
        string normalized = NormalizeFurigana(
            FocusPattern().Replace(sentence, match => $"《{FuriganaParser.ToPlainText(match.Groups[1].Value)}》"),
            level);
        string instruction = type == KanjiQuestionType.Reading ? ChildMessages.KanjiReadingInstruction : ChildMessages.KanjiWritingInstruction;
        return new LearningUnit(QuestionKind.Kanji, null, null,
            [Shuffle(new ChoiceQuestion(instruction, normalized, choices, response.AnswerIndex), random)]);
    }

    public static LearningUnit ParseReading(string json, int level, QuestionKind kind, int questionCount, Random random)
    {
        ReadingResponse response = Deserialize<ReadingResponse>(json);
        string passage = NormalizeFurigana(Require(response.Passage, "passage").Trim(), level);
        string title = NormalizeFurigana(Require(response.Title, "title").Trim(), level);
        string plainPassage = FuriganaParser.ToPlainText(passage);

        (int min, int max) = PassageLength(level);
        int length = plainPassage.Count(c => !char.IsWhiteSpace(c));
        if (length < min * 7 / 10 || length > max * 13 / 10)
        {
            throw new QuestionValidationException($"The passage has {length} characters, expected {min}-{max}.");
        }

        if (response.Questions is not { } questions || questions.Count != questionCount)
        {
            throw new QuestionValidationException($"Expected {questionCount} questions.");
        }

        string searchablePassage = WithoutSpaces(plainPassage);
        var parsed = new List<ChoiceQuestion>();
        foreach (ReadingQuestionResponse question in questions)
        {
            string evidence = WithoutSpaces(FuriganaParser.ToPlainText(Require(question.Evidence, "evidence")));
            if (evidence.Length == 0 || !searchablePassage.Contains(evidence, StringComparison.Ordinal))
            {
                throw new QuestionValidationException("Each question must quote its evidence from the passage.");
            }

            IReadOnlyList<string> choices = ValidateChoices(question.Choices, question.AnswerIndex)
                .Select(choice => NormalizeFurigana(choice, level))
                .ToList();
            string prompt = NormalizeFurigana(Require(question.Question, "question"), level);
            parsed.Add(Shuffle(new ChoiceQuestion(null, prompt, choices, question.AnswerIndex), random));
        }

        return new LearningUnit(kind, title, passage, parsed);
    }

    // Keeps furigana only where the word has a kanji the child has not learned yet.
    public static string NormalizeFurigana(string markup, int level)
    {
        IReadOnlyList<FuriganaSegment> segments;
        try
        {
            segments = FuriganaParser.Parse(markup);
        }
        catch (FormatException ex)
        {
            throw new QuestionValidationException(ex.Message);
        }

        var builder = new StringBuilder();
        foreach (FuriganaSegment segment in segments)
        {
            bool hasUnlearned = segment.Text.Any(c => KanjiCurriculum.IsKanji(c) && !KanjiCurriculum.IsLearned(c, level));
            if (segment.Reading is null)
            {
                if (hasUnlearned)
                {
                    throw new QuestionValidationException($"Unlearned kanji without furigana: {segment.Text}");
                }

                builder.Append(segment.Text);
            }
            else if (hasUnlearned)
            {
                if (!segment.Reading.All(IsKana))
                {
                    throw new QuestionValidationException($"Furigana must be kana: {segment.Reading}");
                }

                builder.Append('[').Append(segment.Text).Append('|').Append(segment.Reading).Append(']');
            }
            else
            {
                builder.Append(segment.Text);
            }
        }

        return builder.ToString();
    }

    public static (int Min, int Max) PassageLength(int level) => level switch
    {
        1 => (100, 180),
        2 => (150, 250),
        3 => (200, 320),
        4 => (250, 400),
        5 => (300, 480),
        6 => (350, 550),
        _ => throw new ArgumentOutOfRangeException(nameof(level))
    };

    private static IReadOnlyList<string> ValidateChoices(List<string>? choices, int answerIndex)
    {
        if (choices is null || choices.Count != ChoiceCount || answerIndex is < 0 or >= ChoiceCount)
        {
            throw new QuestionValidationException("A question needs four choices and a valid answer index.");
        }

        List<string> trimmed = choices.Select(choice => choice.Trim()).ToList();
        if (trimmed.Any(choice => choice.Length == 0)
            || trimmed.Select(choice => WithoutSpaces(SafePlainText(choice))).Distinct().Count() != ChoiceCount)
        {
            throw new QuestionValidationException("Choices must be four different, non-empty answers.");
        }

        return trimmed;
    }

    // The model tends to put the answer first, so the choices are shuffled here.
    private static ChoiceQuestion Shuffle(ChoiceQuestion question, Random random)
    {
        int[] order = Enumerable.Range(0, question.Choices.Count).ToArray();
        random.Shuffle(order);
        return question with
        {
            Choices = order.Select(i => question.Choices[i]).ToList(),
            AnswerIndex = Array.IndexOf(order, question.AnswerIndex)
        };
    }

    private static T Deserialize<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions)
                ?? throw new QuestionValidationException("The response is empty.");
        }
        catch (JsonException ex)
        {
            throw new QuestionValidationException($"The response is not valid JSON: {ex.Message}");
        }
    }

    private static string Require(string? value, string name) =>
        string.IsNullOrWhiteSpace(value) ? throw new QuestionValidationException($"{name} is missing.") : value;

    private static string SafePlainText(string markup)
    {
        try
        {
            return FuriganaParser.ToPlainText(markup);
        }
        catch (FormatException ex)
        {
            throw new QuestionValidationException(ex.Message);
        }
    }

    private static string WithoutSpaces(string text) =>
        string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static bool IsKana(string text) => text.Length > 0 && text.All(IsKana);

    private static bool IsKana(char c) => c is (>= 'ぁ' and <= 'ゖ') or (>= 'ァ' and <= 'ヺ') or 'ー';

    private static JsonObject ObjectSchema(params (string Name, JsonNode Schema)[] properties)
    {
        var props = new JsonObject();
        foreach ((string name, JsonNode schema) in properties)
        {
            props[name] = schema;
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray(properties.Select(p => (JsonNode)JsonValue.Create(p.Name)!).ToArray()),
            ["additionalProperties"] = false
        };
    }

    private static JsonObject StringSchema() => new() { ["type"] = "string" };

    private static JsonObject IntegerSchema() => new() { ["type"] = "integer" };

    private static JsonObject ArraySchema(JsonNode items) => new() { ["type"] = "array", ["items"] = items };

    [GeneratedRegex("《([^《》]+)》")]
    private static partial Regex FocusPattern();

    private sealed record KanjiResponse(
        [property: JsonPropertyName("sentence")] string? Sentence,
        [property: JsonPropertyName("choices")] List<string>? Choices,
        [property: JsonPropertyName("answer_index")] int AnswerIndex);

    private sealed record ReadingResponse(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("passage")] string? Passage,
        [property: JsonPropertyName("questions")] List<ReadingQuestionResponse>? Questions);

    private sealed record ReadingQuestionResponse(
        [property: JsonPropertyName("question")] string? Question,
        [property: JsonPropertyName("choices")] List<string>? Choices,
        [property: JsonPropertyName("answer_index")] int AnswerIndex,
        [property: JsonPropertyName("evidence")] string? Evidence);
}
