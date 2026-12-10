namespace ManabiTime;

internal enum CalculationOperation
{
    Addition,
    Subtraction
}

internal static class CalculationOperationExtensions
{
    public static string Symbol(this CalculationOperation operation) => operation switch
    {
        CalculationOperation.Addition => "+",
        CalculationOperation.Subtraction => "-",
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };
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
    private readonly CalculationOperation operation;
    private readonly Random random;

    private LearningSession(CalculationOperation operation, int questionCount, Random random)
    {
        this.operation = operation;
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
        CalculationOperation operation,
        int questionCount,
        Random? random = null)
    {
        if (operation is not CalculationOperation.Addition and not CalculationOperation.Subtraction)
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        if (questionCount is < 1 or > 20)
        {
            throw new ArgumentOutOfRangeException(nameof(questionCount), "問題数は1〜20問です。");
        }

        return new LearningSession(operation, questionCount, random ?? Random.Shared);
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
        int left = random.Next(1, 21);
        int right = operation == CalculationOperation.Addition
            ? random.Next(1, 21)
            : random.Next(1, left + 1);
        int answer = operation == CalculationOperation.Addition
            ? left + right
            : left - right;

        return new CalculationQuestion(left, right, operation, answer, CreateChoices(answer, random));
    }

    private static IReadOnlyList<int> CreateChoices(int answer, Random random)
    {
        int minimum = Math.Max(0, answer - 10);
        int maximum = answer + 10;
        var choices = new HashSet<int> { answer };
        while (choices.Count < 4)
        {
            choices.Add(random.Next(minimum, maximum + 1));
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
