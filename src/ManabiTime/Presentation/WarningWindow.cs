using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ManabiTime.Text;

namespace ManabiTime.Presentation;

// Small topmost notice that never takes focus, so an ongoing game keeps receiving input.
internal sealed class WarningWindow : Window
{
    private static readonly TimeSpan DisplayTime = TimeSpan.FromSeconds(15);
    private readonly DispatcherTimer closeTimer = new() { Interval = DisplayTime };

    public WarningWindow(int remainingMinutes)
    {
        Title = "学びタイム";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF6, 0xD8));
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xB4, 0x29));
        BorderThickness = new Thickness(3);

        var message = new TextBlock { FontSize = 22, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
        Furigana.Apply(message, ChildMessages.Warning);
        var remaining = new TextBlock { FontSize = 28, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) };
        Furigana.Apply(remaining, ChildMessages.Remaining(remainingMinutes));
        remaining.Name = "WarningRemainingText";

        var panel = new StackPanel { Margin = new Thickness(20, 14, 20, 16) };
        panel.Children.Add(message);
        panel.Children.Add(remaining);
        Content = panel;

        closeTimer.Tick += (_, _) => Close();
        Loaded += (_, _) =>
        {
            Rect area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 16;
            Top = area.Bottom - ActualHeight - 16;
            closeTimer.Start();
        };
        Closed += (_, _) => closeTimer.Stop();
        MouseLeftButtonUp += (_, _) => Close();
    }
}
