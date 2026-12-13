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
// The app keeps furigana on unlearned kanji and on character names in stories.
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
        - このルールは本文だけでなく、題名・設問・選択肢のすべてに当てはめる。[言|い]う、[気持|きも]ち、[見|み]るのような、よく使う言葉にもかならずふりがなをつける。ただし「ふりがなをつけない」と指示された場所にはつけない。
        - 半角の [ ] | と《 》は、このルールと指示された使い方以外では使わない。
        - 別の指定がない限り、使ってよい漢字は「使える漢字」の一覧にあるものだけ。それ以外の言葉はひらがなかカタカナで書く。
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
              - 登場人物に名前をつけるなら、基本は「はる」「ゆい」のような自然なひらがなの名前にする。習った漢字を無理に当てたり、数字や記号を名前の代わりに使ったりしない。
              - 人物名には「使える漢字」にない漢字も使ってよい。漢字の名前には、習った漢字でも名前全体にふりがなをつける（例: [陽菜|ひな]）。ひらがなの名前はそのまま書く。
              - character_names に、本文に登場する漢字の人物名を、ふりがな付きで1回ずつ書く。漢字の名前がなければ空の配列にする。題名・本文・設問・選択肢では、同じ名前をふりがなも含めて同じ形で書く。選択肢にだけ出てくる人物名はひらがなにする。
              設問は「だれが」「どうしたか」「なぜそうしたか」「どんな気持ちか」「できごとの順番」などから選びます。
              """
            : """
              オリジナルの短い説明文を書いてください。1つのことがらについて、理由や順序、具体的な例を使ってわかりやすく説明します。
              設問は「何について説明しているか」「理由」「順序」「例として挙げられていること」などから選びます。
              """;

        (string Name, JsonNode Schema)[] properties =
        [
            ("title", StringSchema()),
            ("passage", StringSchema()),
            ("questions", ArraySchema(ObjectSchema(
                ("question", StringSchema()),
                ("choices", ArraySchema(StringSchema())),
                ("answer_index", IntegerSchema()),
                ("evidence", StringSchema()))))
        ];
        if (kind == QuestionKind.StoryReading)
        {
            properties = [.. properties, ("character_names", ArraySchema(StringSchema()))];
        }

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
            ObjectSchema(properties));
    }

    // Models often miss furigana on a few words; pointing at the problem and asking for a fix
    // succeeds far more often than regenerating from scratch with the same prompt.
    public static AiQuestionRequest CreateRepairRequest(AiQuestionRequest request, string invalidJson, string problem) =>
        request with
        {
            UserPrompt = $"""
                {request.UserPrompt}

                あなたの前回の回答は、次の問題があって使えませんでした。
                問題点: {problem}

                前回の回答:
                {invalidJson}

                前回の回答をもとに、表記のルールを守って問題点を直した、完全なJSONをもう一度出力してください。
                """
        };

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

        string focusText = SafePlainText(focus.Groups[1].Value);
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
        IReadOnlyList<FuriganaSegment> passageSegments = ParseFurigana(Require(response.Passage, "passage").Trim());
        HashSet<FuriganaSegment>? characterNames = kind == QuestionKind.StoryReading
            ? ReadCharacterNames(response.CharacterNames, passageSegments)
            : null;
        string passage = NormalizeFurigana(passageSegments, level, characterNames);
        string title = NormalizeReadingText(Require(response.Title, "title").Trim());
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
            string evidence = WithoutSpaces(SafePlainText(Require(question.Evidence, "evidence")));
            if (evidence.Length == 0 || !searchablePassage.Contains(evidence, StringComparison.Ordinal))
            {
                throw new QuestionValidationException("Each question must quote its evidence from the passage.");
            }

            IReadOnlyList<string> choices = ValidateChoices(question.Choices, question.AnswerIndex)
                .Select(NormalizeReadingText)
                .ToList();
            string prompt = NormalizeReadingText(Require(question.Question, "question"));
            parsed.Add(Shuffle(new ChoiceQuestion(null, prompt, choices, question.AnswerIndex), random));
        }

        return new LearningUnit(kind, title, passage, parsed);

        string NormalizeReadingText(string text) =>
            NormalizeFurigana(ParseFurigana(text), level, characterNames);
    }

    private static HashSet<FuriganaSegment> ReadCharacterNames(
        List<string?>? names, IReadOnlyList<FuriganaSegment> passage)
    {
        if (names is null)
        {
            throw new QuestionValidationException("character_names に漢字の人物名をふりがな付きで書いてください。なければ空の配列にしてください。");
        }

        var result = new HashSet<FuriganaSegment>();
        foreach (string? name in names)
        {
            IReadOnlyList<FuriganaSegment> segments = ParseFurigana(Require(name, "character_names").Trim());
            if (segments.Count != 1 || segments[0] is not { Reading: { } reading } segment
                || !segment.Text.Any(KanjiCurriculum.IsKanji) || !IsKana(reading) || !passage.Contains(segment))
            {
                throw new QuestionValidationException(
                    $"character_names の「{name}」は名前全体を [名前|よみ] の形で書き、本文にも同じ形で書いてください。");
            }

            result.Add(segment);
        }

        return result;
    }

    public static string NormalizeFurigana(string markup, int level) =>
        NormalizeFurigana(ParseFurigana(markup), level, null);

    private static string NormalizeFurigana(
        IReadOnlyList<FuriganaSegment> segments, int level, IReadOnlySet<FuriganaSegment>? characterNames)
    {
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
            else if (hasUnlearned || characterNames?.Contains(segment) == true)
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

    private static string SafePlainText(string markup) =>
        string.Concat(ParseFurigana(markup).Select(segment => segment.Text));

    private static IReadOnlyList<FuriganaSegment> ParseFurigana(string markup)
    {
        try
        {
            return FuriganaParser.Parse(CleanMarkup(markup));
        }
        catch (FormatException ex)
        {
            throw new QuestionValidationException(ex.Message);
        }
    }

    // Models sometimes wrap kana-only words in brackets (e.g. [つないで] or [おつかい|おつかい]);
    // those brackets carry no furigana and are removed, innermost first, before parsing.
    private static string CleanMarkup(string markup)
    {
        string previous;
        do
        {
            previous = markup;
            markup = RedundantBracketPattern().Replace(markup, match =>
                match.Groups[1].Value.Any(KanjiCurriculum.IsKanji) ? match.Value : match.Groups[1].Value);
        }
        while (markup != previous);

        return markup;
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

    [GeneratedRegex(@"\[([^\[\]|]*)(?:\|[^\[\]|]*)?\]")]
    private static partial Regex RedundantBracketPattern();

    private sealed record KanjiResponse(
        [property: JsonPropertyName("sentence")] string? Sentence,
        [property: JsonPropertyName("choices")] List<string>? Choices,
        [property: JsonPropertyName("answer_index")] int AnswerIndex);

    private sealed record ReadingResponse(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("passage")] string? Passage,
        [property: JsonPropertyName("questions")] List<ReadingQuestionResponse>? Questions,
        [property: JsonPropertyName("character_names")] List<string?>? CharacterNames);

    private sealed record ReadingQuestionResponse(
        [property: JsonPropertyName("question")] string? Question,
        [property: JsonPropertyName("choices")] List<string>? Choices,
        [property: JsonPropertyName("answer_index")] int AnswerIndex,
        [property: JsonPropertyName("evidence")] string? Evidence);
}
