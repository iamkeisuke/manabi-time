using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using ManabiTime.Platform.Windows;
using ManabiTime.Text;

namespace ManabiTime.Presentation;

// Covers a monitor that does not show the learning screen, so other apps there cannot be used.
internal sealed class ScreenCoverWindow : Window
{
    private readonly ScreenRect bounds;
    private bool allowClose;

    public ScreenCoverWindow(ScreenRect bounds)
    {
        this.bounds = bounds;
        Title = "学びタイム";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF8, 0xFF));

        var message = new TextBlock
        {
            FontSize = 32,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        Furigana.Apply(message, ChildMessages.OtherScreen);
        message.Name = "ScreenCoverText";
        Content = message;

        SourceInitialized += (_, _) =>
            NativeMethods.PlaceTopmost(new WindowInteropHelper(this).Handle, this.bounds);
    }

    public void CloseCover()
    {
        allowClose = true;
        Close();
    }

    // Blocks Alt+F4 on the cover; only the learning flow can remove it.
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = !allowClose;
        base.OnClosing(e);
    }
}
