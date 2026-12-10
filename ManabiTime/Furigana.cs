using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;

namespace ManabiTime;

internal static class Furigana
{
    public static void Apply(TextBlock target, string markup)
    {
        target.Inlines.Clear();
        double readingSize = Math.Max(9, target.FontSize * 0.5);
        foreach (FuriganaSegment segment in FuriganaParser.Parse(markup))
        {
            if (segment.Reading is null)
            {
                target.Inlines.Add(new Run(segment.Text));
                continue;
            }

            var ruby = new StackPanel();
            ruby.Children.Add(new TextBlock
            {
                Text = segment.Reading,
                FontSize = readingSize,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            ruby.Children.Add(new TextBlock
            {
                Text = segment.Text,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            target.Inlines.Add(new InlineUIContainer(ruby)
            {
                BaselineAlignment = BaselineAlignment.TextBottom
            });
        }

        AutomationProperties.SetName(target, FuriganaParser.ToPlainText(markup));
    }

    public static void Apply(Button target, string markup)
    {
        var text = new TextBlock();
        Apply(text, markup);
        target.Content = text;
        AutomationProperties.SetName(target, FuriganaParser.ToPlainText(markup));
    }
}
