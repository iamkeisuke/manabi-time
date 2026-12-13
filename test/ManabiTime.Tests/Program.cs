using System.Net;
using ManabiTime.Configuration;
using ManabiTime.Learning;
using ManabiTime.Learning.Ai;
using ManabiTime.Platform.Windows;
using ManabiTime.Text;
using ManabiTime.Timing;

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
    foreach (string key in new[] { "Mix", "ReadingCount", "ReadingQuestionsPerPassage", "AiEndpoint", "AiDeployment" })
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
        || old.HasAiEndpoint)
    {
        throw new InvalidOperationException("Settings from the first release should load with defaults.");
    }

    AppSettings withAi = saved with
    {
        Mix = new QuestionMix(2, 1, 1, 0),
        ReadingCount = ReadingCountUnit.PerPassage,
        AiEndpoint = "https://example.openai.azure.com",
        AiDeployment = "gpt-mini"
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

{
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
    var client = new AzureOpenAiClient(new HttpClient(handler), new AiConnection("https://example.openai.azure.com", "dep", "secret"));
    string content = await client.GetJsonAsync(JapaneseQuestionFactory.CreateKanjiRequest(1, '一', KanjiQuestionType.Reading), CancellationToken.None);
    if (content != """{"ok":true}"""
        || handler.LastRequest?.RequestUri?.ToString() != "https://example.openai.azure.com/openai/v1/chat/completions"
        || handler.LastRequest.Headers.GetValues("api-key").Single() != "secret"
        || !handler.LastBody!.Contains("\"model\":\"dep\"")
        || !handler.LastBody.Contains("json_schema"))
    {
        throw new InvalidOperationException("Azure OpenAI request was not built correctly.");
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
        var failing = new AzureOpenAiClient(new HttpClient(new FakeHandler(status, body)), new AiConnection("https://example.openai.azure.com", "dep", "secret"));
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
    }

    // Invalid output falls back to math worth the same number of 問.
    var garbage = new AzureOpenAiClient(new HttpClient(new FakeHandler(HttpStatusCode.OK,
        """{"choices":[{"finish_reason":"stop","message":{"content":"{}"}}]}""")), new AiConnection("https://example.openai.azure.com", "dep", "k"));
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
        var repairClient = new AzureOpenAiClient(new HttpClient(repairHandler), new AiConnection("https://example.openai.azure.com", "dep", "k"));
        var repairGenerator = new QuestionGenerator(1, repairClient, new Random(1), CancellationToken.None);
        LearningUnit repaired = await repairGenerator.CreateAsync(new PlannedUnit(QuestionKind.StoryReading, 1, 1));
        if (repaired.Kind != QuestionKind.StoryReading
            || repaired.Questions.Count != 1
            || repairHandler.RequestCount != 2
            || repairHandler.LastBody?.Contains("Unlearned kanji") != true)
        {
            throw new InvalidOperationException("Invalid output must be repaired by a follow-up request.");
        }
    }

    // An invalid key disables AI for the rest of the session.
    AiException? reported = null;
    var unauthorized = new AzureOpenAiClient(new HttpClient(new FakeHandler(HttpStatusCode.Unauthorized, "")), new AiConnection("https://example.openai.azure.com", "dep", "k"));
    var disabled = new QuestionGenerator(1, unauthorized, new Random(1), CancellationToken.None, onFailure: ex => reported = ex);
    LearningUnit replaced = await disabled.CreateAsync(new PlannedUnit(QuestionKind.Kanji, 1, 1));
    if (replaced.Kind != QuestionKind.Math || replaced.Questions.Count != 1 || disabled.AiEnabled || reported?.Failure != AiFailure.Unauthorized)
    {
        throw new InvalidOperationException("An invalid key must disable AI questions.");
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
