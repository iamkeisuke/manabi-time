using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using ManabiTime.Configuration;
using ManabiTime.Diagnostics;
using ManabiTime.Learning;
using ManabiTime.Learning.Ai;
using ManabiTime.Platform.Windows;
using ManabiTime.Text;
using ManabiTime.Timing;
using ManabiTime.Updates;

static void Check(TimeSpan duration, TimeSpan elapsed, TimerProgress expected)
{
    TimerProgress actual = TimerProgress.Calculate(duration, elapsed);
    if (actual != expected)
    {
        throw new InvalidOperationException($"Expected {expected}, got {actual}.");
    }
}

Check(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(24), new(6, false, false));
Check(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(25), new(5, true, false));
Check(TimeSpan.FromMinutes(5), TimeSpan.Zero, new(5, true, false));
Check(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(59), new(1, true, false));
Check(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(30), new(0, false, true));
Check(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(31), new(0, false, true));

static bool IsValidForLevel(int level, CalculationQuestion q) => (level, q.Operation) switch
{
    (1, CalculationOperation.Addition) => q.Left >= 1 && q.Right >= 1 && q.Answer <= 10,
    (1, CalculationOperation.Subtraction) => q.Left <= 10 && q.Right >= 1 && q.Answer >= 0,
    (2, CalculationOperation.Addition) => q.Left <= 9 && q.Right <= 9 && q.Answer >= 11,
    (2, CalculationOperation.Subtraction) => q.Left is >= 11 and <= 18 && q.Right <= 9 && q.Left % 10 < q.Right,
    (3, CalculationOperation.Addition) => q.Left >= 10 && q.Right >= 10 && q.Answer <= 99,
    (3, CalculationOperation.Subtraction) => q.Left <= 99 && q.Right >= 10 && q.Answer >= 1,
    (4, CalculationOperation.Multiplication) => q.Left is >= 1 and <= 9 && q.Right is >= 1 and <= 9,
    (5, CalculationOperation.Addition) => q.Left >= 100 && q.Right >= 100 && q.Answer <= 999,
    (5, CalculationOperation.Subtraction) => q.Left <= 999 && q.Right >= 100 && q.Answer >= 1,
    (5, CalculationOperation.Division) => q.Right is >= 2 and <= 9 && q.Answer is >= 1 and <= 9,
    (6, CalculationOperation.Multiplication) => q.Left is >= 10 and <= 999 && q.Right is >= 2 and <= 9,
    (6, CalculationOperation.Division) => q.Right is >= 2 and <= 9 && q.Answer is >= 10 and <= 30,
    _ => false
};

for (int level = DifficultyLevel.Min; level <= DifficultyLevel.Max; level++)
{
    var seen = new HashSet<CalculationOperation>();
    for (int seed = 0; seed < 100; seed++)
    {
        var random = new Random(seed);
        for (int n = 0; n < 20; n++)
        {
            CalculationQuestion question = MathQuestions.Create(level, random);
            seen.Add(question.Operation);
            if (question.Choices.Count != 4
                || question.Choices.Distinct().Count() != 4
                || !question.Choices.Contains(question.Answer)
                || question.Choices.Any(choice => choice < 0))
            {
                throw new InvalidOperationException("Question choices must be four unique values including the answer.");
            }

            int expectedAnswer = question.Operation switch
            {
                CalculationOperation.Addition => question.Left + question.Right,
                CalculationOperation.Subtraction => question.Left - question.Right,
                CalculationOperation.Multiplication => question.Left * question.Right,
                _ => question.Left / question.Right
            };
            if (question.Answer != expectedAnswer
                || question.Answer < 0
                || (question.Operation == CalculationOperation.Division && question.Left % question.Right != 0)
                || !IsValidForLevel(level, question))
            {
                throw new InvalidOperationException($"Level {level} generated an invalid question: {question}");
            }

            ChoiceQuestion choice = MathQuestions.ToChoiceQuestion(question);
            if (choice.Choices[choice.AnswerIndex] != question.Answer.ToString())
            {
                throw new InvalidOperationException("Choice question must point at the correct answer.");
            }
        }
    }

    int expectedKinds = level switch { 4 => 1, 5 => 3, _ => 2 };
    if (seen.Count != expectedKinds)
    {
        throw new InvalidOperationException($"Level {level} should mix {expectedKinds} kinds of calculation.");
    }
}

{
    LearningSession session = LearningSession.Create(1, 2, new Random(7));
    ChoiceQuestion first = session.CurrentQuestion;
    int wrong = (first.AnswerIndex + 1) % first.Choices.Count;
    if (session.SubmitAnswer(wrong) != AnswerResult.Incorrect
        || session.SubmitAnswer(wrong) != AnswerResult.Incorrect
        || session.QuestionCount != 4
        || session.IncorrectCount != 2
        || session.CompletedCount != 0
        || session.CurrentQuestion != first)
    {
        throw new InvalidOperationException("Each incorrect answer must add one question and keep the same question.");
    }

    for (int i = 1; i <= 4; i++)
    {
        AnswerResult expected = i == 4 ? AnswerResult.Completed : AnswerResult.Correct;
        if (session.SubmitAnswer(session.CurrentQuestion.AnswerIndex) != expected)
        {
            throw new InvalidOperationException("Session must complete after the increased question count.");
        }
    }
}

foreach (string message in ChildMessages.All
    .Concat([ChildMessages.Remaining(5), ChildMessages.Progress(1, 5), ChildMessages.Completed(5),
        ChildMessages.Completed(5, exitOnCompletion: true)]))
{
    if (FuriganaParser.ContainsUnannotatedKanji(message))
    {
        throw new InvalidOperationException($"Child-facing message has kanji without furigana: {message}");
    }
}

if (FuriganaParser.ToPlainText("[学|まな]びの[時間|じかん]") != "学びの時間"
    || !FuriganaParser.ContainsUnannotatedKanji("学びの時間")
    || ChildMessages.MinuteReading(1) != "ぷん"
    || ChildMessages.MinuteReading(2) != "ふん"
    || ChildMessages.MinuteReading(10) != "ぷん"
    || ChildMessages.MinuteReading(15) != "ふん")
{
    throw new InvalidOperationException("Furigana helpers returned unexpected values.");
}

foreach (string invalid in new[] { "[学]", "[学|]", "[学|まな", "学]", "a|b" })
{
    try
    {
        FuriganaParser.Parse(invalid);
        throw new InvalidOperationException($"Invalid markup should be rejected: {invalid}");
    }
    catch (FormatException)
    {
    }
}

try
{
    LearningSession.Create(1, 0);
    throw new InvalidOperationException("A zero-question session should be rejected.");
}
catch (ArgumentOutOfRangeException)
{
}

foreach (int invalidLevel in new[] { 0, 7 })
{
    try
    {
        LearningSession.Create(invalidLevel, 5);
        throw new InvalidOperationException($"Level {invalidLevel} should be rejected.");
    }
    catch (ArgumentOutOfRangeException)
    {
    }
}

foreach (string invalidPin in new[] { "123", "123456789", "12a4", "１２３４", "" })
{
    if (PinHasher.IsValidFormat(invalidPin))
    {
        throw new InvalidOperationException($"PIN format should be rejected: {invalidPin}");
    }
}

AppSettings saved = AppSettings.Create(45, 3, 7, "2468");
if (!saved.VerifyPin("2468") || saved.VerifyPin("2469") || saved.VerifyPin("12") || saved.PinHash.Contains("2468"))
{
    throw new InvalidOperationException("PIN verification failed.");
}

AppSettings changedPin = saved.WithPin("13579");
if (changedPin.VerifyPin("2468") || !changedPin.VerifyPin("13579") || changedPin.PinSalt == saved.PinSalt)
{
    throw new InvalidOperationException("Changing the PIN should replace the salted hash.");
}

string settingsDir = Path.Combine(Path.GetTempPath(), "ManabiTime.Tests." + Guid.NewGuid().ToString("N"));
try
{
    var store = new SettingsStore(Path.Combine(settingsDir, "settings.json"));
    if (store.Load() is not null)
    {
        throw new InvalidOperationException("A missing settings file should load as null.");
    }

    store.Save(saved);
    AppSettings? loaded = store.Load();
    if (loaded != saved || !loaded.VerifyPin("2468") || File.Exists(store.FilePath + ".tmp"))
    {
        throw new InvalidOperationException("Settings should round-trip through the file.");
    }

    var legacy = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(store.FilePath))!;
    foreach (string key in new[] { "Mix", "ReadingCount", "ReadingQuestionsPerPassage", "AiEndpoint", "AiDeployment", "LogMaxSizeMiB" })
    {
        if (!legacy.Remove(key))
        {
            throw new InvalidOperationException($"Saved settings should contain {key}.");
        }
    }

    File.WriteAllText(store.FilePath, legacy.ToJsonString());
    if (store.Load() is not { } old
        || old.Mix != QuestionMix.MathOnly
        || old.ReadingCount != ReadingCountUnit.PerQuestion
        || old.ReadingQuestionsPerPassage != AppSettings.DefaultReadingQuestionsPerPassage
        || old.HasAiEndpoint
        || old.LogMaxSizeMiB != 20)
    {
        throw new InvalidOperationException("Settings from the first release should load with defaults.");
    }

    AppSettings withAi = saved with
    {
        Mix = new QuestionMix(2, 1, 1, 0),
        ReadingCount = ReadingCountUnit.PerPassage,
        AiEndpoint = "https://example.openai.azure.com",
        AiDeployment = "gpt-mini",
        LogMaxSizeMiB = 50
    };
    store.Save(withAi.Validated());
    if (store.Load() != withAi)
    {
        throw new InvalidOperationException("AI settings should round-trip through the file.");
    }

    var zeroMinutes = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(store.FilePath))!;
    zeroMinutes["PlayMinutes"] = 0;
    File.WriteAllText(store.FilePath, zeroMinutes.ToJsonString());
    if (store.Load() != (withAi with { PlayMinutes = 1 }))
    {
        throw new InvalidOperationException("Previously saved zero minutes must load as one minute without changing other settings.");
    }

    zeroMinutes.Remove("PlayMinutes");
    store.Save(withAi);
    foreach (AppSettings invalid in new[]
    {
        saved with { PlayMinutes = -1 },
        saved with { PlayMinutes = 0 },
        saved with { PlayMinutes = 1441 },
        saved with { Mix = new QuestionMix(0, 0, 0, 0) },
        saved with { Mix = new QuestionMix(11, 0, 0, 0) },
        saved with { ReadingQuestionsPerPassage = 6 },
        saved with { LogMaxSizeMiB = 0 },
        saved with { LogMaxSizeMiB = -1 },
        saved with { AiEndpoint = "http://example.openai.azure.com" },
        saved with { AiEndpoint = "https://example.openai.azure.com/openai/v1" },
        saved with { AiDeployment = "bad name" }
    })
    {
        try
        {
            invalid.Validated();
            throw new InvalidOperationException($"Invalid settings should be rejected: {invalid}");
        }
        catch (InvalidDataException)
        {
        }
    }

    foreach (string corrupt in new[]
    {
        "{",
        "null",
        zeroMinutes.ToJsonString(),
        File.ReadAllText(store.FilePath).Replace("\"PlayMinutes\": 45", "\"PlayMinutes\": -1"),
        File.ReadAllText(store.FilePath).Replace("\"Level\": 3", "\"Level\": 7")
    })
    {
        File.WriteAllText(store.FilePath, corrupt);
        try
        {
            store.Load();
            throw new InvalidOperationException($"Corrupt settings should be rejected: {corrupt}");
        }
        catch (InvalidDataException)
        {
        }
    }
}
finally
{
    Directory.Delete(settingsDir, recursive: true);
}

int[] kanjiPerLevel = Enumerable.Range(DifficultyLevel.Min, DifficultyLevel.Max).Select(l => KanjiCurriculum.NewKanji(l).Length).ToArray();
string allKanji = KanjiCurriculum.LearnedKanji(DifficultyLevel.Max);
if (!kanjiPerLevel.SequenceEqual([40, 40, 80, 80, 100, 100])
    || allKanji.Distinct().Count() != 440
    || !allKanji.All(KanjiCurriculum.IsKanji)
    || KanjiCurriculum.IsLearned(KanjiCurriculum.NewKanji(2)[0], 1)
    || !KanjiCurriculum.IsLearned(KanjiCurriculum.NewKanji(1)[0], 2))
{
    throw new InvalidOperationException("Kanji levels must split grades 1-3 into halves without duplicates.");
}

{
    var allocation = QuestionPlanner.Allocate(new QuestionMix(3, 1, 1, 0), 10);
    if (allocation.Sum(a => a.Count) != 10
        || allocation.Single(a => a.Kind == QuestionKind.Math).Count != 6
        || allocation.Any(a => a.Kind == QuestionKind.ExpositoryReading))
    {
        throw new InvalidOperationException("Weights must be allocated proportionally and add up to the total.");
    }

    for (int count = LearningSession.MinQuestions; count <= LearningSession.MaxQuestions; count++)
    {
        var mix = new QuestionMix(1, 2, 3, 4);
        if (QuestionPlanner.Allocate(mix, count).Sum(a => a.Count) != count
            || QuestionPlanner.Plan(mix, count, true, ReadingCountUnit.PerQuestion, 3, new Random(count)).Sum(u => u.CountValue) != count)
        {
            throw new InvalidOperationException($"Planned questions must add up to {count}.");
        }
    }

    var offline = QuestionPlanner.Plan(QuestionMix.Single(QuestionKind.StoryReading), 5, false, ReadingCountUnit.PerQuestion, 3, new Random(1));
    if (offline.Count != 5 || offline.Any(u => u.Kind != QuestionKind.Math))
    {
        throw new InvalidOperationException("Without AI every question must be math.");
    }

    var split = QuestionPlanner.Plan(QuestionMix.Single(QuestionKind.StoryReading), 4, true, ReadingCountUnit.PerQuestion, 3, new Random(1));
    var perPassage = QuestionPlanner.Plan(QuestionMix.Single(QuestionKind.ExpositoryReading), 2, true, ReadingCountUnit.PerPassage, 3, new Random(1));
    if (!split.Select(u => (u.SubQuestions, u.CountValue)).SequenceEqual([(2, 2), (2, 2)])
        || !perPassage.All(u => u is { SubQuestions: 3, CountValue: 1 }) || perPassage.Count != 2)
    {
        throw new InvalidOperationException("Reading questions must be split into passages.");
    }
}

{
    // A passage of 3 questions counted as one 問; a wrong answer adds another passage.
    var created = new List<PlannedUnit>();
    var session = new LearningSession(
        [new PlannedUnit(QuestionKind.StoryReading, 3, 1)],
        plan =>
        {
            created.Add(plan);
            LearningUnit math = MathQuestions.CreateUnit(1, plan.SubQuestions, new Random(created.Count));
            return Task.FromResult(math with { Kind = plan.Kind, Title = "t", Passage = "p" });
        },
        ReadingCountUnit.PerPassage,
        3);

    if (session.SubmitAnswer(session.CurrentQuestion.AnswerIndex) != AnswerResult.Correct
        || session.SubmitAnswer((session.CurrentQuestion.AnswerIndex + 1) % 4) != AnswerResult.Incorrect
        || session.QuestionCount != 2
        || created.Last() != new PlannedUnit(QuestionKind.StoryReading, 3, 1)
        || session.SubmitAnswer(session.CurrentQuestion.AnswerIndex) != AnswerResult.Correct
        || session.CompletedCount != 0
        || session.SubmitAnswer(session.CurrentQuestion.AnswerIndex) != AnswerResult.Correct
        || session.CompletedCount != 1)
    {
        throw new InvalidOperationException("A passage must count once when all of its questions are answered.");
    }

    for (int i = 0; i < 3; i++)
    {
        AnswerResult expected = i == 2 ? AnswerResult.Completed : AnswerResult.Correct;
        if (session.SubmitAnswer(session.CurrentQuestion.AnswerIndex) != expected)
        {
            throw new InvalidOperationException("The extra passage must complete the session.");
        }
    }
}

static string Json(object value) => System.Text.Json.JsonSerializer.Serialize(value,
    new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

{
    string systemPrompt = JapaneseQuestionFactory.CreateKanjiRequest(1, '一', KanjiQuestionType.Reading).SystemPrompt;
    string[] requiredRules =
    [
        "暴力・恐怖・差別・病気・死",
        "実在の人物や商品名・宗教・政治",
        "正解は必ず1つ",
        "[漢字|よみ]",
        "ひらがなのふりがな",
        "送りがなは外",
        "題名・本文・設問・選択肢",
        "ふりがななしと指示された箇所",
        "[ ] | と《 》",
        "使える漢字",
        "ひらがなかカタカナ",
        "算用数字"
    ];
    if (systemPrompt.Length >= 360 || requiredRules.Any(rule => !systemPrompt.Contains(rule, StringComparison.Ordinal)))
    {
        throw new InvalidOperationException("The compact shared prompt must retain its constraints within the size budget.");
    }
}

{
    char target = KanjiCurriculum.NewKanji(1)[0];
    string kanjiJson = Json(new Dictionary<string, object>
    {
        ["sentence"] = $"《[{target}|ひと]》つの[林檎|りんご]を[食|た]べる。",
        ["choices"] = new[] { "いち", "ひと", "に", "さん" },
        ["answer_index"] = 1
    });
    for (int seed = 0; seed < 20; seed++)
    {
        LearningUnit unit = JapaneseQuestionFactory.ParseKanji(kanjiJson, 1, target, KanjiQuestionType.Reading, new Random(seed));
        ChoiceQuestion q = unit.Questions.Single();
        if (q.Choices[q.AnswerIndex] != "ひと" || q.Prompt != $"《{target}》つの[林檎|りんご]を[食|た]べる。")
        {
            throw new InvalidOperationException($"Kanji question was not normalized correctly: {q}");
        }
    }

    foreach (string bad in new[]
    {
        kanjiJson.Replace("[食|た]", "食"),
        kanjiJson.Replace("《", "").Replace("》", ""),
        kanjiJson.Replace("\"さん\"", "\"いち\""),
        kanjiJson.Replace("\"answer_index\":1", "\"answer_index\":4")
    })
    {
        try
        {
            JapaneseQuestionFactory.ParseKanji(bad, 1, target, KanjiQuestionType.Reading, new Random(1));
            throw new InvalidOperationException($"Invalid kanji question should be rejected: {bad}");
        }
        catch (QuestionValidationException)
        {
        }
    }

    if (JapaneseQuestionFactory.NormalizeFurigana("[山|やま]と[海|うみ]", 1) != "山と[海|うみ]")
    {
        throw new InvalidOperationException("Furigana must be kept only on unlearned kanji.");
    }

    if (JapaneseQuestionFactory.NormalizeFurigana("[はじめての[おつかい]]", 1) != "はじめてのおつかい"
        || JapaneseQuestionFactory.NormalizeFurigana("[山|やま]に[のぼる]", 1) != "山にのぼる"
        || JapaneseQuestionFactory.NormalizeFurigana("[おつかい|おつかい]", 1) != "おつかい")
    {
        throw new InvalidOperationException("Redundant brackets around kana must be removed.");
    }

    string passage = string.Concat(Enumerable.Repeat("ねこが にわで あそびました。", 8));
    string ReadingJson(string evidence, string? passageText = null, string title = "ねこ",
        string prompt = "ねこは どこで あそびましたか。", string firstChoice = "にわ",
        string[]? characterNames = null) => Json(new Dictionary<string, object>
    {
        ["character_names"] = characterNames ?? [],
        ["title"] = title,
        ["passage"] = passageText ?? passage,
        ["questions"] = new[]
        {
            new Dictionary<string, object>
            {
                ["question"] = prompt,
                ["choices"] = new[] { firstChoice, "へや", "こうえん", "かわ" },
                ["answer_index"] = 0,
                ["evidence"] = evidence
            }
        }
    });

    LearningUnit reading = JapaneseQuestionFactory.ParseReading(ReadingJson("にわであそびました"), 1, QuestionKind.StoryReading, 1, new Random(3));
    if (reading.Passage != passage || reading.Questions[0].Choices[reading.Questions[0].AnswerIndex] != "にわ")
    {
        throw new InvalidOperationException("Reading question was not parsed correctly.");
    }

    foreach ((string json, int count) in new[] { (ReadingJson("いぬがはしりました"), 1), (ReadingJson("にわで"), 2) })
    {
        try
        {
            JapaneseQuestionFactory.ParseReading(json, 1, QuestionKind.StoryReading, count, new Random(1));
            throw new InvalidOperationException("Invalid reading question should be rejected.");
        }
        catch (QuestionValidationException)
        {
        }
    }

    const string evidence = "にわであそびました";
    string namedPassage = $"[一|はじめ]は[木|き]のそばにえんぴつを[一|ひと]つおき、[陽菜|ひな]とあそびました。{passage}";
    string namedStory = ReadingJson(
        "一は木のそばにえんぴつを一つおき、陽菜とあそびました。",
        namedPassage, "[一|はじめ]と[陽菜|ひな]", "[一|はじめ]はだれとあそびましたか。", "[陽菜|ひな]です",
        characterNames: ["[一|はじめ]", "[陽菜|ひな]"]);
    LearningUnit named = JapaneseQuestionFactory.ParseReading(namedStory, 1, QuestionKind.StoryReading, 1, new Random(1));
    ChoiceQuestion namedQuestion = named.Questions.Single();
    if (named.Title != "[一|はじめ]と[陽菜|ひな]"
        || named.Passage != $"[一|はじめ]は木のそばにえんぴつを一つおき、[陽菜|ひな]とあそびました。{passage}"
        || namedQuestion.Prompt != "[一|はじめ]はだれとあそびましたか。"
        || namedQuestion.Choices[namedQuestion.AnswerIndex] != "[陽菜|ひな]です")
    {
        throw new InvalidOperationException("Story names must keep furigana in every displayed field, unlike ordinary learned words.");
    }

    try
    {
        string missingReading = ReadingJson(evidence, namedPassage.Replace("[一|はじめ]", "一"),
            characterNames: ["[一|はじめ]", "[陽菜|ひな]"]);
        JapaneseQuestionFactory.ParseReading(missingReading, 1, QuestionKind.StoryReading, 1, new Random(1));
        throw new InvalidOperationException("A story must include the declared name with its furigana in the passage.");
    }
    catch (QuestionValidationException ex) when (ex.Message.Contains("character_names"))
    {
    }

    string readableStory = $"女の子のはるは、ケーキをもってきました。女の子の一人が、にわでそれをみました。{passage}";
    LearningUnit readable = JapaneseQuestionFactory.ParseReading(ReadingJson(evidence, readableStory),
        1, QuestionKind.StoryReading, 1, new Random(1));
    if (readable.Passage != readableStory)
    {
        throw new InvalidOperationException("Kana names, ordinary number compounds and long vowel marks must be preserved.");
    }
}

DirectoryInfo themeTestDir = Directory.CreateTempSubdirectory("ManabiTime.ReadingThemes.");
try
{
    var themeLog = new LocalLog(Path.Combine(themeTestDir.FullName, "logs"));
    ReadingThemes? bundled = ReadingThemes.Load(Path.Combine(AppContext.BaseDirectory, ReadingThemes.FileName), themeLog);
    if (bundled is null || bundled.Story.Length != 300 || bundled.Expository.Length != 300)
    {
        throw new InvalidOperationException("The shipped reading catalog must load with 300 themes per genre.");
    }

    string customPath = Path.Combine(themeTestDir.FullName, ReadingThemes.FileName);
    File.WriteAllText(customPath, """{"story":["紙の船の旅"],"expository":["紙の折り目"]}""");
    ReadingThemes? custom = ReadingThemes.Load(customPath, themeLog);
    if (custom is null || custom.Story.Single() != "紙の船の旅" || custom.Expository.Single() != "紙の折り目")
    {
        throw new InvalidOperationException("Reading themes must come from the file, not built-in lists.");
    }

    File.WriteAllText(customPath, """{"story":["紙の船の旅","紙の船の旅"],"expository":["紙の折り目"]}""");
    if (ReadingThemes.Load(customPath, themeLog) is not null
        || ReadingThemes.Load(Path.Combine(themeTestDir.FullName, "missing.json"), themeLog) is not null)
    {
        throw new InvalidOperationException("Missing or invalid catalogs must be rejected.");
    }
}
finally
{
    themeTestDir.Delete(recursive: true);
}

string logTestDir = Path.Combine(Path.GetTempPath(), "ManabiTime.LogTests." + Guid.NewGuid().ToString("N"));
try
{
    var log = new LocalLog(logTestDir, 1);
    var failures = new List<string>();
    log.WriteFailed += failures.Add;
    string payload = string.Concat(Enumerable.Repeat("学", 70_000));
    for (int i = 0; i < 12; i++)
    {
        log.Write("Rotation", new { Index = i, Payload = payload });
        if (Directory.GetFiles(logTestDir).Sum(path => new FileInfo(path).Length) > 1024 * 1024)
        {
            throw new InvalidOperationException("UTF-8 log bytes must never exceed the total capacity.");
        }
    }

    string[] files = Directory.GetFiles(logTestDir);
    int[] retained = files.SelectMany(File.ReadLines).Select(line =>
    {
        using JsonDocument entry = JsonDocument.Parse(line);
        JsonElement details = entry.RootElement.GetProperty("Details");
        if (details.GetProperty("Payload").GetString() != payload)
        {
            throw new InvalidOperationException("Rotating logs must preserve complete Unicode entries.");
        }

        return details.GetProperty("Index").GetInt32();
    }).Order().ToArray();
    if (files.Length != 4 || !retained.SequenceEqual(new[] { 8, 9, 10, 11 }) || failures.Count != 0)
    {
        throw new InvalidOperationException("Rotation must retain the newest four files and delete older entries.");
    }

    string large = new('x', 700_000);
    log.Write("Large", new { Payload = large });
    using (JsonDocument entry = JsonDocument.Parse(File.ReadAllText(Path.Combine(logTestDir, "app.jsonl"))))
    {
        if (entry.RootElement.GetProperty("Details").GetProperty("Payload").GetString() != large
            || Directory.GetFiles(logTestDir).Sum(path => new FileInfo(path).Length) > 1024 * 1024)
        {
            throw new InvalidOperationException("Entries larger than the rotation target must stay complete within the total limit.");
        }
    }

    string before = File.ReadAllText(Path.Combine(logTestDir, "app.jsonl"));
    log.Write("Oversized", new { Payload = new string('x', 1024 * 1024) });
    log.Write("Oversized", new { Payload = new string('x', 1024 * 1024) });
    if (failures.Count != 1 || File.ReadAllText(Path.Combine(logTestDir, "app.jsonl")) != before)
    {
        throw new InvalidOperationException("Oversized entries must report failure without truncating data or repeatedly notifying.");
    }

    log.Write("Recovered", new { });
    log.Write("Oversized", new { Payload = new string('x', 1024 * 1024) });
    if (failures.Count != 2)
    {
        throw new InvalidOperationException("A new logging failure after recovery must notify again.");
    }

    log.SetMaxSizeMiB(2);
    log.Write("BeforeShrink", new { Payload = new string('x', 1_200_000) });
    log.SetMaxSizeMiB(1);
    if (Directory.GetFiles(logTestDir).Sum(path => new FileInfo(path).Length) > 1024 * 1024)
    {
        throw new InvalidOperationException("Reducing capacity must immediately prune old logs to the new limit.");
    }

    var concurrentLog = new LocalLog(Path.Combine(logTestDir, "concurrent"), 1);
    await Task.WhenAll(Enumerable.Range(0, 100).Select(i =>
        Task.Run(() => concurrentLog.Write("Concurrent", new { Index = i }))));
    int[] indices = File.ReadLines(Path.Combine(concurrentLog.DirectoryPath, "app.jsonl")).Select(line =>
    {
        using JsonDocument entry = JsonDocument.Parse(line);
        return entry.RootElement.GetProperty("Details").GetProperty("Index").GetInt32();
    }).Order().ToArray();
    if (!indices.SequenceEqual(Enumerable.Range(0, 100)))
    {
        throw new InvalidOperationException("Concurrent writes must not lose or interleave entries.");
    }
}
finally
{
    if (Directory.Exists(logTestDir))
    {
        Directory.Delete(logTestDir, recursive: true);
    }
}

string aiLogDir = Path.Combine(Path.GetTempPath(), "ManabiTime.AiLogTests." + Guid.NewGuid().ToString("N"));
try
{
    var aiLog = new LocalLog(aiLogDir);
    if (!AiEndpoint.TryNormalize(" https://example.openai.azure.com/openai/v1/ ", out string normalized)
        || normalized != "https://example.openai.azure.com"
        || AiEndpoint.TryNormalize("http://example.openai.azure.com", out _)
        || AiEndpoint.TryNormalize("https://user@example.openai.azure.com", out _)
        || !AiEndpoint.IsValidDeployment("gpt-6-luna")
        || AiEndpoint.IsValidDeployment("a/b"))
    {
        throw new InvalidOperationException("Endpoint normalization returned unexpected values.");
    }

    var handler = new FakeHandler(HttpStatusCode.OK,
        """{"choices":[{"finish_reason":"stop","message":{"content":"{\"ok\":true}"}}]}""");
    var client = new AzureOpenAiClient(new HttpClient(handler), new AiConnection("https://example.openai.azure.com", "dep", "secret"), aiLog);
    AiQuestionRequest loggedRequest = JapaneseQuestionFactory.CreateKanjiRequest(1, '一', KanjiQuestionType.Reading);
    string content = await client.GetJsonAsync(loggedRequest, CancellationToken.None);
    if (content != """{"ok":true}"""
        || handler.LastRequest?.RequestUri?.ToString() != "https://example.openai.azure.com/openai/v1/chat/completions"
        || handler.LastRequest.Headers.GetValues("api-key").Single() != "secret"
        || !handler.LastBody!.Contains("\"model\":\"dep\"")
        || !handler.LastBody.Contains("json_schema"))
    {
        throw new InvalidOperationException("Azure OpenAI request was not built correctly.");
    }

    string logPath = Path.Combine(aiLogDir, "app.jsonl");
    string[] exchange = File.ReadAllLines(logPath);
    using (JsonDocument requestEntry = JsonDocument.Parse(exchange[0]))
    using (JsonDocument responseEntry = JsonDocument.Parse(exchange[1]))
    {
        JsonElement requestDetails = requestEntry.RootElement.GetProperty("Details");
        JsonElement responseDetails = responseEntry.RootElement.GetProperty("Details");
        JsonElement loggedMessages = requestDetails.GetProperty("Body").GetProperty("messages");
        if (exchange.Length != 2
            || requestEntry.RootElement.GetProperty("Event").GetString() != "AiRequest"
            || responseEntry.RootElement.GetProperty("Event").GetString() != "AiResponse"
            || loggedMessages[0].GetProperty("content").GetString() != loggedRequest.SystemPrompt
            || loggedMessages[1].GetProperty("content").GetString() != loggedRequest.UserPrompt
            || requestDetails.GetProperty("Body").GetProperty("response_format").GetProperty("type").GetString() != "json_schema"
            || responseDetails.GetProperty("Body").GetString() != """{"choices":[{"finish_reason":"stop","message":{"content":"{\"ok\":true}"}}]}"""
            || responseDetails.GetProperty("StatusCode").GetInt32() != 200
            || requestDetails.GetProperty("RequestId").GetString() != responseDetails.GetProperty("RequestId").GetString()
            || File.ReadAllText(logPath).Contains("secret"))
        {
            throw new InvalidOperationException("AI logs must contain complete prompts, schema and raw response with a shared ID, but no API key.");
        }
    }

    foreach ((HttpStatusCode status, string body, AiFailure expected, AiAvailability availability) in new[]
    {
        (HttpStatusCode.Unauthorized, "", AiFailure.Unauthorized, AiAvailability.Invalid),
        (HttpStatusCode.NotFound, "", AiFailure.NotFound, AiAvailability.Invalid),
        (HttpStatusCode.TooManyRequests, "", AiFailure.RateLimited, AiAvailability.Unverified),
        (HttpStatusCode.BadRequest, "content_filter", AiFailure.ContentFiltered, AiAvailability.Unverified),
        (HttpStatusCode.ServiceUnavailable, "", AiFailure.Server, AiAvailability.Unverified)
    })
    {
        var failing = new AzureOpenAiClient(new HttpClient(new FakeHandler(status, body)), new AiConnection("https://example.openai.azure.com", "dep", "secret"), aiLog);
        try
        {
            await failing.CheckAsync(CancellationToken.None);
            throw new InvalidOperationException($"{status} should fail.");
        }
        catch (AiException ex) when (ex.Failure == expected)
        {
            if (AiStatus.FromFailure(ex).Availability != availability)
            {
                throw new InvalidOperationException($"{status} should make AI {availability}.");
            }
        }

        string[] failedExchange = File.ReadAllLines(logPath).TakeLast(3).ToArray();
        using JsonDocument failedRequest = JsonDocument.Parse(failedExchange[0]);
        using JsonDocument failedResponse = JsonDocument.Parse(failedExchange[1]);
        using JsonDocument failureEntry = JsonDocument.Parse(failedExchange[2]);
        JsonElement responseDetails = failedResponse.RootElement.GetProperty("Details");
        if (failedResponse.RootElement.GetProperty("Event").GetString() != "AiResponse"
            || responseDetails.GetProperty("Body").GetString() != body
            || responseDetails.GetProperty("StatusCode").GetInt32() != (int)status
            || failedRequest.RootElement.GetProperty("Details").GetProperty("RequestId").GetString()
                != responseDetails.GetProperty("RequestId").GetString()
            || failureEntry.RootElement.GetProperty("Details").GetProperty("Failure").GetString() != expected.ToString())
        {
            throw new InvalidOperationException("Unsuccessful HTTP responses must be logged before error classification.");
        }
    }

    foreach (string rawResponse in new[]
    {
        "This is not JSON.\n生成に失敗しました。",
        """{"choices":[{"finish_reason":"content_filter","message":{"content":null}}]}"""
    })
    {
        var invalid = new AzureOpenAiClient(new HttpClient(new FakeHandler(HttpStatusCode.OK, rawResponse)),
            new AiConnection("https://example.openai.azure.com", "dep", "test-api-key"), aiLog);
        try
        {
            await invalid.CheckAsync(CancellationToken.None);
            throw new InvalidOperationException("Invalid or filtered responses must fail.");
        }
        catch (AiException ex) when (ex.Failure is AiFailure.InvalidResponse or AiFailure.ContentFiltered)
        {
        }

        using JsonDocument entry = JsonDocument.Parse(File.ReadAllLines(logPath)[^2]);
        if (entry.RootElement.GetProperty("Event").GetString() != "AiResponse"
            || entry.RootElement.GetProperty("Details").GetProperty("Body").GetString() != rawResponse)
        {
            throw new InvalidOperationException("Raw invalid and filtered responses must be preserved before parsing.");
        }
    }

    {
        string key = "test-api-key-\"\\値";
        string echoed = Json(new Dictionary<string, object>
        {
            ["choices"] = new[]
            {
                new Dictionary<string, object>
                {
                    ["message"] = new Dictionary<string, object> { ["content"] = key }
                }
            }
        });
        var redactingHandler = new FakeHandler(HttpStatusCode.OK, echoed);
        var redacting = new AzureOpenAiClient(new HttpClient(redactingHandler),
            new AiConnection("https://example.openai.azure.com", "dep", key), aiLog);
        AiQuestionRequest request = loggedRequest with { UserPrompt = "Keep this request: " + key };
        if (await redacting.GetJsonAsync(request, CancellationToken.None) != key)
        {
            throw new InvalidOperationException("Log redaction must not alter the actual response.");
        }

        string[] redacted = File.ReadAllLines(logPath).TakeLast(2).ToArray();
        using JsonDocument requestEntry = JsonDocument.Parse(redacted[0]);
        using JsonDocument responseEntry = JsonDocument.Parse(redacted[1]);
        string? loggedPrompt = requestEntry.RootElement.GetProperty("Details").GetProperty("Body")
            .GetProperty("messages")[1].GetProperty("content").GetString();
        string? loggedResponse = responseEntry.RootElement.GetProperty("Details").GetProperty("Body").GetString();
        if (loggedPrompt != "Keep this request: [REDACTED]"
            || loggedResponse is null || !loggedResponse.Contains("[REDACTED]")
            || loggedResponse.Contains(key) || loggedResponse.Contains(JsonSerializer.Serialize(key)[1..^1])
            || System.Text.Json.Nodes.JsonNode.Parse(redactingHandler.LastBody!)?["messages"]?[1]?["content"]?.GetValue<string>() != request.UserPrompt)
        {
            throw new InvalidOperationException("Raw and JSON-escaped API keys must be redacted only in logs.");
        }
    }

    foreach (Exception error in new Exception[]
    {
        new HttpRequestException("test-api-key should not be logged"),
        new OperationCanceledException("test-api-key should not be logged")
    })
    {
        using var cancellation = new CancellationTokenSource();
        if (error is OperationCanceledException)
        {
            cancellation.Cancel();
        }

        var disconnected = new AzureOpenAiClient(new HttpClient(new ErrorHandler(error)),
            new AiConnection("https://example.openai.azure.com", "dep", "test-api-key"), aiLog);
        try
        {
            await disconnected.CheckAsync(cancellation.Token);
            throw new InvalidOperationException("Failed requests must preserve their error behavior.");
        }
        catch (AiException ex) when (error is HttpRequestException && ex.Failure == AiFailure.Network)
        {
        }
        catch (OperationCanceledException) when (error is OperationCanceledException)
        {
        }

        string[] failed = File.ReadAllLines(logPath).TakeLast(2).ToArray();
        using JsonDocument requestEntry = JsonDocument.Parse(failed[0]);
        using JsonDocument failureEntry = JsonDocument.Parse(failed[1]);
        if (requestEntry.RootElement.GetProperty("Event").GetString() != "AiRequest"
            || failureEntry.RootElement.GetProperty("Event").GetString() != "AiFailure"
            || failureEntry.RootElement.GetProperty("Details").GetProperty("Failure").GetString()
                != (error is HttpRequestException ? "Network" : "Canceled")
            || failed.Any(line => line.Contains("test-api-key")))
        {
            throw new InvalidOperationException("Network errors and cancellations must be logged without exception secrets.");
        }
    }

    {
        string blockedPath = Path.Combine(aiLogDir, "blocked");
        File.WriteAllText(blockedPath, "This is a file, not a directory.");
        var blockedLog = new LocalLog(blockedPath);
        var warnings = new List<string>();
        blockedLog.WriteFailed += warnings.Add;
        var working = new AzureOpenAiClient(new HttpClient(new FakeHandler(HttpStatusCode.OK,
            """{"choices":[{"message":{"content":"OK"}}]}""")),
            new AiConnection("https://example.openai.azure.com", "dep", "test-api-key"), blockedLog);
        await working.CheckAsync(CancellationToken.None);
        if (warnings.Count != 1 || !warnings[0].Contains(blockedPath))
        {
            throw new InvalidOperationException("Log failures must notify without breaking AI or repeatedly warning.");
        }
    }

    // Invalid output falls back to math worth the same number of 問.
    var garbage = new AzureOpenAiClient(new HttpClient(new FakeHandler(HttpStatusCode.OK,
        """{"choices":[{"finish_reason":"stop","message":{"content":"{}"}}]}""")), new AiConnection("https://example.openai.azure.com", "dep", "k"), aiLog);
    var generator = new QuestionGenerator(1, garbage, new Random(1), CancellationToken.None);
    LearningUnit fallback = await generator.CreateAsync(new PlannedUnit(QuestionKind.StoryReading, 3, 3));
    if (fallback.Kind != QuestionKind.Math || fallback.Questions.Count != 3 || !generator.AiEnabled)
    {
        throw new InvalidOperationException("Invalid AI output must fall back to math questions.");
    }

    // Output that fails validation is sent back once so the model can repair its own answer.
    {
        string passage = string.Concat(Enumerable.Repeat("ねこがにわであそびました。", 8));
        string Reading(string passageText) => Json(new Dictionary<string, object>
        {
            ["character_names"] = Array.Empty<string>(),
            ["title"] = "ねこ",
            ["passage"] = passageText,
            ["questions"] = new[]
            {
                new Dictionary<string, object>
                {
                    ["question"] = "ねこはどこであそびましたか。",
                    ["choices"] = new[] { "にわ", "へや", "こうえん", "かわ" },
                    ["answer_index"] = 0,
                    ["evidence"] = "にわであそびました"
                }
            }
        });
        string Chat(string content) => Json(new Dictionary<string, object>
        {
            ["choices"] = new[]
            {
                new Dictionary<string, object>
                {
                    ["finish_reason"] = "stop",
                    ["message"] = new Dictionary<string, object> { ["content"] = content }
                }
            }
        });

        var repairHandler = new FakeHandler(HttpStatusCode.OK,
            Chat(Reading("議だ。" + passage)), // 議 is unlearned at level 1 and has no furigana.
            Chat(Reading(passage)));
        var repairClient = new AzureOpenAiClient(new HttpClient(repairHandler), new AiConnection("https://example.openai.azure.com", "dep", "repair-key"), aiLog);
        int entriesBeforeRepair = File.ReadAllLines(logPath).Length;
        var repairGenerator = new QuestionGenerator(1, repairClient, new Random(1), CancellationToken.None);
        LearningUnit repaired = await repairGenerator.CreateAsync(new PlannedUnit(QuestionKind.StoryReading, 1, 1));
        if (repaired.Kind != QuestionKind.StoryReading
            || repaired.Questions.Count != 1
            || repairHandler.RequestCount != 2
            || repairHandler.LastBody?.Contains("Unlearned kanji") != true)
        {
            throw new InvalidOperationException("Invalid output must be repaired by a follow-up request.");
        }

        string[] repairEntries = File.ReadAllLines(logPath).Skip(entriesBeforeRepair).ToArray();
        using JsonDocument repairRequest = JsonDocument.Parse(repairEntries[2]);
        using JsonDocument originalResponse = JsonDocument.Parse(repairEntries[1]);
        using JsonDocument repairedResponse = JsonDocument.Parse(repairEntries[3]);
        if (repairEntries.Length != 4
            || !System.Text.Json.Nodes.JsonNode.DeepEquals(
                System.Text.Json.Nodes.JsonNode.Parse(repairRequest.RootElement.GetProperty("Details").GetProperty("Body").GetRawText()),
                System.Text.Json.Nodes.JsonNode.Parse(repairHandler.LastBody!))
            || originalResponse.RootElement.GetProperty("Details").GetProperty("Body").GetString() != Chat(Reading("議だ。" + passage))
            || repairedResponse.RootElement.GetProperty("Details").GetProperty("Body").GetString() != Chat(Reading(passage)))
        {
            throw new InvalidOperationException("Every repair request and response must be logged in full.");
        }
    }

    // An invalid key disables AI for the rest of the session.
    AiException? reported = null;
    var unauthorized = new AzureOpenAiClient(new HttpClient(new FakeHandler(HttpStatusCode.Unauthorized, "")), new AiConnection("https://example.openai.azure.com", "dep", "k"), aiLog);
    var disabled = new QuestionGenerator(1, unauthorized, new Random(1), CancellationToken.None, onFailure: ex => reported = ex);
    LearningUnit replaced = await disabled.CreateAsync(new PlannedUnit(QuestionKind.Kanji, 1, 1));
    if (replaced.Kind != QuestionKind.Math || replaced.Questions.Count != 1 || disabled.AiEnabled || reported?.Failure != AiFailure.Unauthorized)
    {
        throw new InvalidOperationException("An invalid key must disable AI questions.");
    }
}
finally
{
    if (Directory.Exists(aiLogDir))
    {
        Directory.Delete(aiLogDir, recursive: true);
    }
}

{
    using RSA signer = RSA.Create(3072);
    using RSA publicKey = RSA.Create();
    publicKey.ImportSubjectPublicKeyInfo(signer.ExportSubjectPublicKeyInfo(), out _);
    byte[] installer = "installer test payload"u8.ToArray();
    byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new
    {
        package = "ManabiTime-Setup-win-x64",
        version = "0.2.0",
        size = installer.Length,
        sha256 = Convert.ToHexString(SHA256.HashData(installer))
    });
    byte[] signature = signer.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
    string Envelope(byte[] data) => JsonSerializer.Serialize(new { manifest = data, signature });
    string signed = Envelope(manifest);
    Version current = new(0, 1, 0, 0);
    using var metadata = new HttpClient(new FakeHandler(HttpStatusCode.OK, signed));
    UpdatePackage package = await UpdatePackage.FindAsync(metadata, publicKey, current, CancellationToken.None)
        ?? throw new InvalidOperationException("A newer signed update must be offered.");
    foreach (Version upToDate in new[] { new Version(0, 2, 0, 0), new Version(0, 3, 0, 0) })
    {
        if (await UpdatePackage.FindAsync(metadata, publicKey, upToDate, CancellationToken.None) is not null)
        {
            throw new InvalidOperationException("Reinstalling or downgrading to an older release is not allowed.");
        }
    }

    byte[] tampered = (byte[])manifest.Clone();
    tampered[^1] ^= 1;
    foreach (string invalid in new[] { Envelope(tampered), new string('a', 8193) })
    {
        using var badMetadata = new HttpClient(new FakeHandler(HttpStatusCode.OK, invalid));
        await ExpectInvalidUpdateAsync(() => UpdatePackage.FindAsync(badMetadata, publicKey, current, CancellationToken.None));
    }

    using var missing = new HttpClient(new FakeHandler(HttpStatusCode.NotFound, ""));
    if (await UpdatePackage.FindAsync(missing, publicKey, current, CancellationToken.None) is not null)
    {
        throw new InvalidOperationException("A release without an update manifest must leave the current version in place.");
    }

    var download = new FakeHandler(HttpStatusCode.OK, "installer test payload");
    using var http = new HttpClient(download);
    using var file = new MemoryStream();
    await package.DownloadAsync(http, file, CancellationToken.None);
    file.Position = 0;
    await package.VerifyAsync(file, CancellationToken.None);
    if (download.LastRequest?.RequestUri?.AbsoluteUri
        != "https://github.com/iamkeisuke/manabi-time/releases/download/v0.2.0/ManabiTime-Setup-0.2.0.exe")
    {
        throw new InvalidOperationException("The installer must come from the app's release for the signed version.");
    }

    file.Position = 0;
    file.WriteByte(0);
    file.Position = 0;
    await ExpectInvalidUpdateAsync(() => package.VerifyAsync(file, CancellationToken.None));

    using var extraBytes = new HttpClient(new FakeHandler(HttpStatusCode.OK, "installer test payload plus untrusted data"));
    using var oversized = new MemoryStream();
    await ExpectInvalidUpdateAsync(() => package.DownloadAsync(extraBytes, oversized, CancellationToken.None));
    if (oversized.Length > package.Size)
    {
        throw new InvalidOperationException("Downloads must not write beyond the signed size.");
    }
}

static async Task ExpectInvalidUpdateAsync(Func<Task> action)
{
    try
    {
        await action();
        throw new InvalidOperationException("An invalid update must be rejected.");
    }
    catch (InvalidDataException)
    {
    }
}

if (OperatingSystem.IsWindows())
{
    string target = "ManabiTime.Tests:" + Guid.NewGuid().ToString("N");
    try
    {
        CredentialStore.Write(target, "key-値");
        if (CredentialStore.Read(target) != "key-値" || !CredentialStore.Delete(target) || CredentialStore.Read(target) is not null || CredentialStore.Delete(target))
        {
            throw new InvalidOperationException("Credential Manager round trip failed.");
        }
    }
    finally
    {
        CredentialStore.Delete(target);
    }
}

Console.WriteLine("Timer and learning checks passed.");

internal sealed class FakeHandler(HttpStatusCode status, params string[] bodies) : HttpMessageHandler
{
    public HttpRequestMessage? LastRequest { get; private set; }
    public string? LastBody { get; private set; }
    public int RequestCount { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastRequest = request;
        LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        string body = bodies[Math.Min(RequestCount, bodies.Length - 1)];
        RequestCount++;
        return new HttpResponseMessage(status) { Content = new StringContent(body) };
    }

}

internal sealed class ErrorHandler(Exception error) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromException<HttpResponseMessage>(error);
}
