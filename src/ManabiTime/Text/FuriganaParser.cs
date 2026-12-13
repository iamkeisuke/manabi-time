namespace ManabiTime.Text;

internal readonly record struct FuriganaSegment(string Text, string? Reading);

// Markup format: plain text with "[漢字|かんじ]" for each word that needs a reading.
internal static class FuriganaParser
{
    public static IReadOnlyList<FuriganaSegment> Parse(string markup)
    {
        var segments = new List<FuriganaSegment>();
        int index = 0;
        while (index < markup.Length)
        {
            int open = markup.IndexOf('[', index);
            string plain = open < 0 ? markup[index..] : markup[index..open];
            if (plain.Contains(']') || plain.Contains('|'))
            {
                throw new FormatException($"Invalid furigana markup: {markup}");
            }

            if (plain.Length > 0)
            {
                segments.Add(new FuriganaSegment(plain, null));
            }

            if (open < 0)
            {
                break;
            }

            int close = markup.IndexOf(']', open);
            string[] parts = close < 0 ? [] : markup[(open + 1)..close].Split('|');
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0
                || parts[0].Contains('[') || parts[1].Contains('['))
            {
                throw new FormatException($"Invalid furigana markup: {markup}");
            }

            segments.Add(new FuriganaSegment(parts[0], parts[1]));
            index = close + 1;
        }

        return segments;
    }

    public static string ToPlainText(string markup) =>
        string.Concat(Parse(markup).Select(segment => segment.Text));

    public static bool ContainsUnannotatedKanji(string markup) =>
        Parse(markup).Any(segment => segment.Reading is null && segment.Text.Any(IsKanji));

    private static bool IsKanji(char c) =>
        c is (>= '\u4E00' and <= '\u9FFF') or (>= '\u3400' and <= '\u4DBF') or '々';
}
