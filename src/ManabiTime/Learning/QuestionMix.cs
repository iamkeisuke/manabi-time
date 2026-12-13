namespace ManabiTime.Learning;

internal enum QuestionKind
{
    Math,
    Kanji,
    StoryReading,
    ExpositoryReading
}

internal static class QuestionKindExtensions
{
    public static IReadOnlyList<QuestionKind> All { get; } = Enum.GetValues<QuestionKind>();

    public static bool IsAiGenerated(this QuestionKind kind) => kind != QuestionKind.Math;

    public static bool IsReading(this QuestionKind kind) =>
        kind is QuestionKind.StoryReading or QuestionKind.ExpositoryReading;

    public static string DisplayName(this QuestionKind kind) => kind switch
    {
        QuestionKind.Math => "算数",
        QuestionKind.Kanji => "漢字",
        QuestionKind.StoryReading => "読解（物語）",
        QuestionKind.ExpositoryReading => "読解（説明文）",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

internal enum ReadingCountUnit
{
    PerQuestion,
    PerPassage
}

// Relative weights of each kind; a kind with weight 0 is never asked.
internal sealed record QuestionMix(int Math, int Kanji, int StoryReading, int ExpositoryReading)
{
    public const int MaxWeight = 10;

    public static QuestionMix MathOnly { get; } = Single(QuestionKind.Math);

    public static QuestionMix Single(QuestionKind kind) => new(
        kind == QuestionKind.Math ? 1 : 0,
        kind == QuestionKind.Kanji ? 1 : 0,
        kind == QuestionKind.StoryReading ? 1 : 0,
        kind == QuestionKind.ExpositoryReading ? 1 : 0);

    public int WeightOf(QuestionKind kind) => kind switch
    {
        QuestionKind.Math => Math,
        QuestionKind.Kanji => Kanji,
        QuestionKind.StoryReading => StoryReading,
        QuestionKind.ExpositoryReading => ExpositoryReading,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public bool IsValid =>
        QuestionKindExtensions.All.All(kind => WeightOf(kind) is >= 0 and <= MaxWeight)
        && QuestionKindExtensions.All.Any(kind => WeightOf(kind) > 0);

    public bool UsesAi => QuestionKindExtensions.All.Any(kind => kind.IsAiGenerated() && WeightOf(kind) > 0);

    // The kind when only one kind has a weight, otherwise null (mixed).
    public QuestionKind? SingleKind
    {
        get
        {
            QuestionKind[] used = QuestionKindExtensions.All.Where(kind => WeightOf(kind) > 0).ToArray();
            return used.Length == 1 ? used[0] : null;
        }
    }
}

// One block of questions shown together: a single math or kanji question, or a reading passage with its questions.
// CountValue is how many "問" the block counts toward the question total.
internal readonly record struct PlannedUnit(QuestionKind Kind, int SubQuestions, int CountValue);

internal static class QuestionPlanner
{
    public const int MinReadingQuestionsPerPassage = 1;
    public const int MaxReadingQuestionsPerPassage = 5;

    public static IReadOnlyList<PlannedUnit> Plan(
        QuestionMix mix,
        int questionCount,
        bool aiEnabled,
        ReadingCountUnit readingCount,
        int readingQuestionsPerPassage,
        Random random)
    {
        // While AI questions are unavailable, everything is math but the saved mix is kept.
        QuestionMix effective = aiEnabled ? mix : QuestionMix.MathOnly;
        var units = new List<PlannedUnit>();
        foreach ((QuestionKind kind, int count) in Allocate(effective, questionCount))
        {
            units.AddRange(Split(kind, count, readingCount, readingQuestionsPerPassage));
        }

        for (int i = units.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (units[i], units[j]) = (units[j], units[i]);
        }

        return units;
    }

    // The block added after an incorrect answer, worth one more "問".
    public static PlannedUnit Extra(QuestionKind kind, ReadingCountUnit readingCount, int readingQuestionsPerPassage) =>
        kind.IsReading() && readingCount == ReadingCountUnit.PerPassage
            ? new PlannedUnit(kind, readingQuestionsPerPassage, 1)
            : new PlannedUnit(kind, 1, 1);

    // Largest remainder method, so the counts always add up to questionCount.
    public static IReadOnlyList<(QuestionKind Kind, int Count)> Allocate(QuestionMix mix, int questionCount)
    {
        int total = QuestionKindExtensions.All.Sum(mix.WeightOf);
        var shares = QuestionKindExtensions.All
            .Select(kind => (Kind: kind, Exact: (double)questionCount * mix.WeightOf(kind) / total))
            .Select(share => (share.Kind, Count: (int)Math.Floor(share.Exact), Remainder: share.Exact - Math.Floor(share.Exact)))
            .ToList();

        int missing = questionCount - shares.Sum(share => share.Count);
        foreach (int index in Enumerable.Range(0, shares.Count)
            .Where(i => mix.WeightOf(shares[i].Kind) > 0)
            .OrderByDescending(i => shares[i].Remainder)
            .ThenBy(i => i)
            .Take(missing))
        {
            shares[index] = shares[index] with { Count = shares[index].Count + 1 };
        }

        return shares.Where(share => share.Count > 0).Select(share => (share.Kind, share.Count)).ToList();
    }

    private static IEnumerable<PlannedUnit> Split(QuestionKind kind, int count, ReadingCountUnit readingCount, int perPassage)
    {
        if (!kind.IsReading())
        {
            return Enumerable.Repeat(new PlannedUnit(kind, 1, 1), count);
        }

        if (readingCount == ReadingCountUnit.PerPassage)
        {
            return Enumerable.Repeat(new PlannedUnit(kind, perPassage, 1), count);
        }

        // Spread the questions evenly over as few passages as possible (e.g. 4 questions, 3 per passage -> 2 + 2).
        int passages = (count + perPassage - 1) / perPassage;
        return Enumerable.Range(0, passages).Select(i =>
        {
            int size = count / passages + (i < count % passages ? 1 : 0);
            return new PlannedUnit(kind, size, size);
        });
    }
}
