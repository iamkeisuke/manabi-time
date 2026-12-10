namespace ManabiTime;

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

// Levels roughly follow the order of the Japanese elementary school curriculum.
internal static class DifficultyLevel
{
    public const int Min = 1;
    public const int Max = 6;

    public static IReadOnlyList<string> Descriptions { get; } =
    [
        "レベル1：小1前半（10までのたし算・ひき算）",
        "レベル2：小1後半（くり上がり・くり下がりのある計算）",
        "レベル3：小2前半（2けたのたし算・ひき算）",
        "レベル4：小2後半（かけ算九九）",
        "レベル5：小3前半（3けたのたし算・ひき算、九九のわり算）",
        "レベル6：小3後半（2〜3けた×1けた、わり算）"
    ];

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

internal sealed class LearningSession
{
    private readonly int level;
    private readonly Random random;

    private LearningSession(int level, int questionCount, Random random)
    {
        this.level = level;
        this.random = random;
        QuestionCount = questionCount;
        CurrentQuestion = CreateQuestion();
    }

    // Grows by one for each incorrect answer so guessing every choice costs extra questions.
    public int QuestionCount { get; private set; }
    public int CompletedCount { get; private set; }
    public int IncorrectCount { get; private set; }
    public CalculationQuestion CurrentQuestion { get; private set; }

    public static LearningSession Create(
        int level,
        int questionCount,
        Random? random = null)
    {
        if (!DifficultyLevel.IsValid(level))
        {
            throw new ArgumentOutOfRangeException(nameof(level), "レベルは1〜6です。");
        }

        if (questionCount is < 1 or > 20)
        {
            throw new ArgumentOutOfRangeException(nameof(questionCount), "問題数は1〜20問です。");
        }

        return new LearningSession(level, questionCount, random ?? Random.Shared);
    }

    public AnswerResult SubmitAnswer(int answer)
    {
        if (CompletedCount == QuestionCount)
        {
            throw new InvalidOperationException("The learning session is already completed.");
        }

        if (answer != CurrentQuestion.Answer)
        {
            IncorrectCount++;
            QuestionCount++;
            return AnswerResult.Incorrect;
        }

        CompletedCount++;
        if (CompletedCount == QuestionCount)
        {
            return AnswerResult.Completed;
        }

        CurrentQuestion = CreateQuestion();
        return AnswerResult.Correct;
    }

    private CalculationQuestion CreateQuestion()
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
