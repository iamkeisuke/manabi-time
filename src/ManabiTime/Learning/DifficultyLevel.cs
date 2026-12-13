namespace ManabiTime.Learning;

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
