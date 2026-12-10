namespace ManabiTime;

// Child-facing text in furigana markup. Every kanji here must carry a reading.
internal static class ChildMessages
{
    public const string Ready = "[時間|じかん]を[決|き]めて、はじめるを[押|お]してね。";
    public const string Playing = "ゲームの[時間|じかん]を[楽|たの]しもう。";
    public const string Warning = "もうすぐ[学|まな]びの[時間|じかん]だよ。ゲームの[区切|くぎ]りをつけよう。";
    public const string TimerStopped = "タイマーを[止|と]めました。";
    public const string LearningEnded = "[学習|がくしゅう]を[終|お]わりました。[次|つぎ]の[時間|じかん]を[決|き]めてね。";
    public const string LearningTitle = "[学|まな]びのじかん！";
    public const string Correct = "せいかい！[次|つぎ]の[問題|もんだい]に[進|すす]もう。";
    public const string Incorrect = "おしい！もう[一度|いちど][考|かんが]えてみよう。[問題|もんだい]が1[問|もん]ふえたよ。";
    public const string CompleteTitle = "やったね！";
    public const string ReturnToGame = "ゲームにもどる";
    public const string ParentCancelLearning = "[保護者|ほごしゃ]：[学習|がくしゅう]を[中止|ちゅうし]して[戻|もど]る";
    public const string ParentStop = "[保護者|ほごしゃ]：タイマーを[止|と]めて[戻|もど]る";
    public const string OtherScreen = "[学|まな]びのじかんだよ。[問題|もんだい]はとなりの[画面|がめん]にあるよ。";
    public const string CannotCloseLearning = "[問題|もんだい]をぜんぶ[解|と]くまで[閉|と]じられないよ。";
    public const string CannotCloseTimer =
        "タイマーが[動|うご]いているあいだは[閉|と]じられないよ。[保護者|ほごしゃ]の[人|ひと]は「タイマーを[止|と]める」を[押|お]してから[閉|と]じてね。";

    public static IReadOnlyList<string> All { get; } =
    [
        Ready, Playing, Warning, TimerStopped, LearningEnded, LearningTitle,
        Correct, Incorrect, CompleteTitle, ReturnToGame, ParentCancelLearning, ParentStop, OtherScreen,
        CannotCloseLearning, CannotCloseTimer
    ];

    public static string Remaining(int minutes) => $"のこり {minutes}[分|{MinuteReading(minutes)}]";

    public static string Progress(int current, int total) => $"{current} / {total} [問|もん]";

    public static string Completed(int questionCount) =>
        $"{questionCount}[問|もん]ぜんぶできたよ。よくがんばったね！まもなくゲームにもどるよ。";

    // 1, 3, 4, 6, 8 and multiples of 10 read "ぷん" (いっぷん, さんぷん, じゅっぷん ...).
    public static string MinuteReading(int minutes) =>
        (minutes % 10) is 0 or 1 or 3 or 4 or 6 or 8 ? "ぷん" : "ふん";
}
