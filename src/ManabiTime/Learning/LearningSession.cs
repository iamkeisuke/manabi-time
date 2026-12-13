namespace ManabiTime.Learning;

internal enum AnswerResult
{
    Incorrect,
    Correct,
    Completed
}

internal sealed class LearningSession
{
    public const int MinQuestions = 1;
    public const int MaxQuestions = 20;

    private readonly List<(PlannedUnit Plan, Task<LearningUnit> Unit)> units;
    private readonly Func<PlannedUnit, Task<LearningUnit>> createUnit;
    private readonly ReadingCountUnit readingCount;
    private readonly int readingQuestionsPerPassage;
    private int unitIndex;
    private int questionIndex;

    // createUnit starts preparing each block right away, so AI questions are generated in the background.
    public LearningSession(
        IReadOnlyList<PlannedUnit> plan,
        Func<PlannedUnit, Task<LearningUnit>> createUnit,
        ReadingCountUnit readingCount,
        int readingQuestionsPerPassage)
    {
        if (plan.Count == 0)
        {
            throw new ArgumentException("A learning session needs at least one question.", nameof(plan));
        }

        this.createUnit = createUnit;
        this.readingCount = readingCount;
        this.readingQuestionsPerPassage = readingQuestionsPerPassage;
        units = plan.Select(unit => (unit, createUnit(unit))).ToList();
        QuestionCount = plan.Sum(unit => unit.CountValue);
    }

    // Grows by one for each incorrect answer so guessing every choice costs extra questions.
    public int QuestionCount { get; private set; }
    public int CompletedCount { get; private set; }
    public int IncorrectCount { get; private set; }
    public bool IsCompleted => unitIndex == units.Count;

    // The UI waits for this before showing the current question.
    public Task<LearningUnit> CurrentUnitTask => units[unitIndex].Unit;

    public LearningUnit CurrentUnit => CurrentUnitTask.IsCompletedSuccessfully
        ? CurrentUnitTask.Result
        : throw new InvalidOperationException("The current question is not ready yet.");

    public int CurrentQuestionIndex => questionIndex;

    public ChoiceQuestion CurrentQuestion => CurrentUnit.Questions[questionIndex];

    public static LearningSession Create(int level, int questionCount, Random? random = null)
    {
        if (!DifficultyLevel.IsValid(level))
        {
            throw new ArgumentOutOfRangeException(nameof(level), $"レベルは{DifficultyLevel.Min}〜{DifficultyLevel.Max}です。");
        }

        if (questionCount is < MinQuestions or > MaxQuestions)
        {
            throw new ArgumentOutOfRangeException(nameof(questionCount), $"問題数は{MinQuestions}〜{MaxQuestions}問です。");
        }

        Random generator = random ?? Random.Shared;
        return new LearningSession(
            Enumerable.Repeat(new PlannedUnit(QuestionKind.Math, 1, 1), questionCount).ToList(),
            unit => Task.FromResult(MathQuestions.CreateUnit(level, unit.CountValue, generator)),
            ReadingCountUnit.PerQuestion,
            QuestionPlanner.MinReadingQuestionsPerPassage);
    }

    public AnswerResult SubmitAnswer(int choiceIndex)
    {
        if (IsCompleted)
        {
            throw new InvalidOperationException("The learning session is already completed.");
        }

        LearningUnit unit = CurrentUnit;
        if (choiceIndex != CurrentQuestion.AnswerIndex)
        {
            IncorrectCount++;
            QuestionCount++;
            PlannedUnit extra = QuestionPlanner.Extra(unit.Kind, readingCount, readingQuestionsPerPassage);
            units.Add((extra, createUnit(extra)));
            return AnswerResult.Incorrect;
        }

        questionIndex++;
        bool unitDone = questionIndex == unit.Questions.Count;
        bool countsWholePassage = unit.Kind.IsReading() && readingCount == ReadingCountUnit.PerPassage;
        if (!countsWholePassage || unitDone)
        {
            CompletedCount++;
        }

        if (unitDone)
        {
            unitIndex++;
            questionIndex = 0;
        }

        return IsCompleted ? AnswerResult.Completed : AnswerResult.Correct;
    }
}
