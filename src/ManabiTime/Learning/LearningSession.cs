namespace ManabiTime.Learning;

internal enum CalculationOperation
{
    Addition,
    Subtraction,
    Multiplication,
    Division
}

internal static class CalculationOperationExtensions
{
    public static string Symbol(this CalculationOperation operation) => operation switch
    {
        CalculationOperation.Addition => "+",
        CalculationOperation.Subtraction => "-",
        CalculationOperation.Multiplication => "×",
        CalculationOperation.Division => "÷",
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };
}

// Levels roughly follow the order of the Japanese elementary school curriculum and are shared by math and Japanese.
internal static class DifficultyLevel
{
    public const int Min = 1;
    public const int Max = 6;

    public static IReadOnlyList<string> Descriptions { get; } =
    [
        "レベル1：小1前半（10までのたし算・ひき算／1年の漢字の前半）",
        "レベル2：小1後半（くり上がり・くり下がり／1年の漢字の後半）",
        "レベル3：小2前半（2けたのたし算・ひき算／2年の漢字の前半）",
        "レベル4：小2後半（かけ算九九／2年の漢字の後半）",
        "レベル5：小3前半（3けたの計算、九九のわり算／3年の漢字の前半）",
        "レベル6：小3後半（2〜3けた×1けた、わり算／3年の漢字の後半）"
    ];

    public static string GradeName(int level) => level switch
    {
        1 => "小学1年生の前半",
        2 => "小学1年生の後半",
        3 => "小学2年生の前半",
        4 => "小学2年生の後半",
        5 => "小学3年生の前半",
        6 => "小学3年生の後半",
        _ => throw new ArgumentOutOfRangeException(nameof(level))
    };

    public static bool IsValid(int level) => level is >= Min and <= Max;

    public static (int Left, int Right, CalculationOperation Operation) CreateOperands(int level, Random random)
    {
        switch (level)
        {
            case 1:
            {
                if (random.Next(2) == 0)
                {
                    int left = random.Next(1, 10);
                    return (left, random.Next(1, 11 - left), CalculationOperation.Addition);
                }

                int minuend = random.Next(2, 11);
                return (minuend, random.Next(1, minuend + 1), CalculationOperation.Subtraction);
            }
            case 2:
            {
                int a = random.Next(2, 10);
                int b = random.Next(Math.Max(2, 11 - a), 10);
                return random.Next(2) == 0
                    ? (a, b, CalculationOperation.Addition)
                    : (a + b, a, CalculationOperation.Subtraction);
            }
            case 3:
            {
                if (random.Next(2) == 0)
                {
                    int left = random.Next(10, 90);
                    return (left, random.Next(10, 100 - left), CalculationOperation.Addition);
                }

                int minuend = random.Next(20, 100);
                return (minuend, random.Next(10, minuend), CalculationOperation.Subtraction);
            }
            case 4:
                return (random.Next(1, 10), random.Next(1, 10), CalculationOperation.Multiplication);
            case 5:
                switch (random.Next(3))
                {
                    case 0:
                    {
                        int left = random.Next(100, 900);
                        return (left, random.Next(100, 1000 - left), CalculationOperation.Addition);
                    }
                    case 1:
                    {
                        int minuend = random.Next(200, 1000);
                        return (minuend, random.Next(100, minuend), CalculationOperation.Subtraction);
                    }
                    default:
                    {
                        int divisor = random.Next(2, 10);
                        return (divisor * random.Next(1, 10), divisor, CalculationOperation.Division);
                    }
                }
            case 6:
            {
                if (random.Next(2) == 0)
                {
                    return (random.Next(10, 1000), random.Next(2, 10), CalculationOperation.Multiplication);
                }

                int divisor = random.Next(2, 10);
                return (divisor * random.Next(10, 31), divisor, CalculationOperation.Division);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(level));
        }
    }
}

internal readonly record struct CalculationQuestion(
    int Left,
    int Right,
    CalculationOperation Operation,
    int Answer,
    IReadOnlyList<int> Choices);

internal enum AnswerResult
{
    Incorrect,
    Correct,
    Completed
}

// Text is furigana markup (see FuriganaParser). "《》" marks the part of a sentence a question is about.
internal sealed record ChoiceQuestion(string? Instruction, string Prompt, IReadOnlyList<string> Choices, int AnswerIndex);

// Questions shown together; reading units also carry the passage the child reads.
internal sealed record LearningUnit(
    QuestionKind Kind,
    string? Title,
    string? Passage,
    IReadOnlyList<ChoiceQuestion> Questions);

internal static class MathQuestions
{
    public static LearningUnit CreateUnit(int level, int questionCount, Random random) =>
        new(QuestionKind.Math, null, null,
            Enumerable.Range(0, questionCount).Select(_ => ToChoiceQuestion(Create(level, random))).ToList());

    public static ChoiceQuestion ToChoiceQuestion(CalculationQuestion question) => new(
        null,
        $"{question.Left} {question.Operation.Symbol()} {question.Right} = ?",
        question.Choices.Select(choice => choice.ToString()).ToList(),
        question.Choices.ToList().IndexOf(question.Answer));

    public static CalculationQuestion Create(int level, Random random)
    {
        (int left, int right, CalculationOperation operation) = DifficultyLevel.CreateOperands(level, random);
        int answer = operation switch
        {
            CalculationOperation.Addition => left + right,
            CalculationOperation.Subtraction => left - right,
            CalculationOperation.Multiplication => left * right,
            CalculationOperation.Division => left / right,
            _ => throw new InvalidOperationException()
        };

        return new CalculationQuestion(left, right, operation, answer, CreateChoices(answer, random));
    }
    // Wrong choices stay close to the answer (and differ by 10 or 100 for larger numbers) so they look plausible.
    private static IReadOnlyList<int> CreateChoices(int answer, Random random)
    {
        var candidates = new List<int>();
        int[] offsets = answer >= 100 ? [1, 2, 10, 20, 100] : answer >= 20 ? [1, 2, 3, 10, 20] : [1, 2, 3, 4, 5];
        foreach (int offset in offsets)
        {
            candidates.Add(answer + offset);
            if (answer - offset >= 0)
            {
                candidates.Add(answer - offset);
            }
        }

        var choices = new List<int> { answer };
        while (choices.Count < 4)
        {
            int index = random.Next(candidates.Count);
            choices.Add(candidates[index]);
            candidates.RemoveAt(index);
        }

        int[] shuffled = choices.ToArray();
        for (int i = shuffled.Length - 1; i > 0; i--)
        {
            int swapIndex = random.Next(i + 1);
            (shuffled[i], shuffled[swapIndex]) = (shuffled[swapIndex], shuffled[i]);
        }

        return shuffled;
    }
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
            throw new ArgumentOutOfRangeException(nameof(level), "レベルは1〜6です。");
        }

        if (questionCount is < MinQuestions or > MaxQuestions)
        {
            throw new ArgumentOutOfRangeException(nameof(questionCount), "問題数は1〜20問です。");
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