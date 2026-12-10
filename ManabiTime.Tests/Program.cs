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

foreach (CalculationOperation operation in Enum.GetValues<CalculationOperation>())
{
    LearningSession session = LearningSession.Create(operation, 20, new Random(42));
    while (session.CompletedCount < session.QuestionCount)
    {
        CalculationQuestion question = session.CurrentQuestion;
        if (question.Choices.Count != 4
            || question.Choices.Distinct().Count() != 4
            || !question.Choices.Contains(question.Answer))
        {
            throw new InvalidOperationException("Question choices must be four unique values including the answer.");
        }

        int expectedAnswer = operation == CalculationOperation.Addition
            ? question.Left + question.Right
            : question.Left - question.Right;
        if (question.Answer != expectedAnswer || question.Answer < 0)
        {
            throw new InvalidOperationException("Generated question has an invalid answer.");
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

{
    LearningSession session = LearningSession.Create(CalculationOperation.Addition, 2, new Random(7));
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
    LearningSession.Create(CalculationOperation.Addition, 0);
    throw new InvalidOperationException("A zero-question session should be rejected.");
}
catch (ArgumentOutOfRangeException)
{
}

foreach (string invalidPin in new[] { "123", "123456789", "12a4", "１２３４", "" })
{
    if (PinHasher.IsValidFormat(invalidPin))
    {
        throw new InvalidOperationException($"PIN format should be rejected: {invalidPin}");
    }
}

AppSettings saved = AppSettings.Create(45, CalculationOperation.Subtraction, 7, "2468");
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

    foreach (string corrupt in new[] { "{", "null", File.ReadAllText(store.FilePath).Replace("45", "0") })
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
