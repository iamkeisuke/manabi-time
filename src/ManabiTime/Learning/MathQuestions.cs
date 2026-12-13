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

internal readonly record struct CalculationQuestion(
    int Left,
    int Right,
    CalculationOperation Operation,
    int Answer,
    IReadOnlyList<int> Choices);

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
