using ManabiTime;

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
        LearningSession session = LearningSession.Create(level, 20, new Random(seed));
        while (session.CompletedCount < session.QuestionCount)
        {
            CalculationQuestion question = session.CurrentQuestion;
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

            AnswerResult result = session.SubmitAnswer(question.Answer);
            AnswerResult expectedResult = session.CompletedCount == session.QuestionCount
                ? AnswerResult.Completed
                : AnswerResult.Correct;
            if (result != expectedResult)
            {
                throw new InvalidOperationException("Correct answer returned an unexpected result.");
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
    CalculationQuestion first = session.CurrentQuestion;
    int wrong = first.Choices.First(choice => choice != first.Answer);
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
        if (session.SubmitAnswer(session.CurrentQuestion.Answer) != expected)
        {
            throw new InvalidOperationException("Session must complete after the increased question count.");
        }
    }
}

foreach (string message in ChildMessages.All
    .Concat([ChildMessages.Remaining(5), ChildMessages.Progress(1, 5), ChildMessages.Completed(5)]))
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

    foreach (string corrupt in new[]
    {
        "{",
        "null",
        File.ReadAllText(store.FilePath).Replace("45", "0"),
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

Console.WriteLine("Timer and learning checks passed.");
