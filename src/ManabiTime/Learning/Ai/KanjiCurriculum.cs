namespace ManabiTime.Learning.Ai;

// 学年別漢字配当表（小1〜小3）を、学年ごとに画数の少ない順（同じ画数は配当表の順）に並べ、
// 前半・後半に半分ずつ分けたもの。レベル1〜6が「小1前半〜小3後半」に対応する。
internal static class KanjiCurriculum
{
    private static readonly string[] NewKanjiByLevel =
    [
        "一九七十人二入八力下口三山子女小上夕千川大土円王火月犬五手水中天日文木六右玉左四",
        "出正生石田白本目立気休糸字耳先早竹虫年百名貝見車赤足村男町雨花学金空青林音校草森",
        "刀丸弓工才万引牛元戸午公今止少心切太内父分方毛友外兄古広市矢台冬半母北用羽回会交光考行合寺自色西多地池当同肉米毎何角汽形言谷作姉図声走体弟売麦来里画岩京近国社知",
        "長直店東歩妹明門夜科活計後思室首秋春食星前昼点南風夏家海記帰原高紙時弱書茶馬魚強教黄黒細週雪船組鳥通野理雲絵間場晴朝答買番園遠楽新数電道話歌語算読聞鳴線親頭顔曜",
        "丁化区反予央去号皿仕写主申世他打代皮氷平由安曲血向死次式守州全有羊両礼列医究局君決住助身対投豆坂返役委育泳岸具幸使始事実取受所昔注定波板表服物放味命油和院屋界客急級苦係研県指持者拾重昭乗相待炭柱度畑発",
        "美秒品負勉面洋員荷起宮庫根酒消神真送息追庭島配倍病部流旅悪階球祭終習宿商章深速族第帳笛転動問飲開寒期軽湖港歯集勝植進短着都湯登等童悲筆遊陽落暗意運温感業詩暑想鉄農葉路駅漢銀鼻福様緑横談調箱練館橋整薬題"
    ];

    private static readonly HashSet<char>[] LearnedByLevel = Enumerable.Range(1, NewKanjiByLevel.Length)
        .Select(level => NewKanjiByLevel.Take(level).SelectMany(kanji => kanji).ToHashSet())
        .ToArray();

    // Kanji introduced at the level; kanji questions ask about these.
    public static string NewKanji(int level) => NewKanjiByLevel[IndexOf(level)];

    // Kanji the child has learned by the end of the level; they are shown without furigana.
    public static string LearnedKanji(int level) => string.Concat(NewKanjiByLevel.Take(IndexOf(level) + 1));

    public static bool IsLearned(char kanji, int level) => LearnedByLevel[IndexOf(level)].Contains(kanji);

    public static bool IsKanji(char c) =>
        c is (>= '\u4E00' and <= '\u9FFF') or (>= '\u3400' and <= '\u4DBF') or '々';

    private static int IndexOf(int level) =>
        DifficultyLevel.IsValid(level) ? level - DifficultyLevel.Min : throw new ArgumentOutOfRangeException(nameof(level));
}
