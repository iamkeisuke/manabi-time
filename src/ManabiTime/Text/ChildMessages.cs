namespace ManabiTime.Text;

// Child-facing text in furigana markup. Every kanji here must carry a reading.
internal static class ChildMessages
{
    public const string Warning = "もうすぐ[学|まな]びの[時間|じかん]だよ。ゲームの[区切|くぎ]りをつけよう。";
    public const string LearningTitle = "[学|まな]びのじかん！";
    public const string Correct = "せいかい！[次|つぎ]の[問題|もんだい]に[進|すす]もう。";
    public const string Incorrect = "おしい！もう[一度|いちど][考|かんが]えてみよう。[問題|もんだい]が1[問|もん]ふえたよ。";
    public const string CompleteTitle = "やったね！";
    public const string ReturnToGame = "ゲームにもどる";
    public const string ExitApp = "アプリを[終了|しゅうりょう]する";
    public const string ParentCancelLearning = "[保護者|ほごしゃ]：[学習|がくしゅう]を[中止|ちゅうし]する";
    public const string OtherScreen = "[学|まな]びのじかんだよ。[問題|もんだい]はとなりの[画面|がめん]にあるよ。";
    public const string CannotCloseLearning = "[問題|もんだい]をぜんぶ[解|と]くまで[閉|と]じられないよ。";
    public const string Preparing = "[問題|もんだい]をじゅんびしているよ。すこしまってね。";
    public const string KanjiReadingInstruction = "せんを[引|ひ]いた[漢字|かんじ]の[読|よ]みかたをえらぼう。";
    public const string KanjiWritingInstruction = "せんを[引|ひ]いたことばを[漢字|かんじ]で[書|か]くと、どれかな？";

    public static IReadOnlyList<string> All { get; } =
    [
        Warning, LearningTitle, Correct, Incorrect, CompleteTitle, ReturnToGame, ExitApp,
        ParentCancelLearning, OtherScreen, CannotCloseLearning, Preparing,
        KanjiReadingInstruction, KanjiWritingInstruction
    ];

    public static string Remaining(int minutes) => $"のこり {minutes}[分|{MinuteReading(minutes)}]";

    public static string Progress(int current, int total) => $"{current} / {total} [問|もん]";

    public static string Completed(int questionCount, bool exitOnCompletion = false) =>
        $"{questionCount}[問|もん]ぜんぶできたよ。よくがんばったね！"
        + (exitOnCompletion ? "まもなくアプリを[終了|しゅうりょう]するよ。" : "まもなくゲームにもどるよ。");

    // 1, 3, 4, 6, 8 and multiples of 10 read "ぷん" (いっぷん, さんぷん, じゅっぷん ...).
    public static string MinuteReading(int minutes) =>
        (minutes % 10) is 0 or 1 or 3 or 4 or 6 or 8 ? "ぷん" : "ふん";
}
