using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using ManabiTime.Text;

namespace ManabiTime.Presentation;

internal static class Furigana
{
    // "《》" marks the part a question is about; it is shown underlined without the brackets.
    public static void Apply(TextBlock target, string markup)
    {
        target.Inlines.Clear();
        double readingSize = Math.Max(9, target.FontSize * 0.5);
        bool emphasized = false;
        foreach (FuriganaSegment segment in FuriganaParser.Parse(markup))
        {
            if (segment.Reading is null)
            {
                var text = new System.Text.StringBuilder();
                foreach (char c in segment.Text)
                {
                    if (c is '《' or '》' or '\n')
                    {
                        AddRun(target, text.ToString(), emphasized);
                        text.Clear();
                        if (c == '\n')
                        {
                            target.Inlines.Add(new LineBreak());
                        }
                        else
                        {
                            emphasized = c == '《';
                        }

                        continue;
                    }

                    if (c != '\r')
                    {
                        text.Append(c);
                    }
                }

                AddRun(target, text.ToString(), emphasized);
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
                HorizontalAlignment = HorizontalAlignment.Center,
                TextDecorations = emphasized ? TextDecorations.Underline : null,
                FontWeight = emphasized ? FontWeights.Bold : FontWeights.Normal
            });
            target.Inlines.Add(new InlineUIContainer(ruby)
            {
                BaselineAlignment = BaselineAlignment.TextBottom
            });
        }

        AutomationProperties.SetName(target, FuriganaParser.ToPlainText(markup));
    }

    private static void AddRun(TextBlock target, string text, bool emphasized)
    {
        if (text.Length == 0)
        {
            return;
        }

        var run = new Run(text);
        if (emphasized)
        {
            run.TextDecorations = TextDecorations.Underline;
            run.FontWeight = FontWeights.Bold;
        }

        target.Inlines.Add(run);
    }

    public static void Apply(Button target, string markup)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = target.FontSize };
        Apply(text, markup);
        target.Content = text;
        AutomationProperties.SetName(target, FuriganaParser.ToPlainText(markup));
    }
}
