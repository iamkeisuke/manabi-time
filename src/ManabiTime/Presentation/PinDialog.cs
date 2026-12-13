using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ManabiTime.Configuration;

namespace ManabiTime.Presentation;

internal sealed class PinDialog : Window
{
    private readonly AppSettings settings;
    private readonly PasswordBox pinBox = new() { Width = 160, Padding = new Thickness(5), MaxLength = 8 };
    private readonly TextBlock errorText = new() { Foreground = System.Windows.Media.Brushes.DarkRed, Margin = new Thickness(0, 8, 0, 0) };

    private PinDialog(AppSettings settings, string purpose)
    {
        this.settings = settings;
        Title = "学びタイム - 保護者の確認";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = true;

        System.Windows.Automation.AutomationProperties.SetName(pinBox, "暗証番号");
        var ok = new Button { Content = "OK", IsDefault = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "キャンセル", IsCancel = true, Padding = new Thickness(12, 4, 12, 4) };
        ok.Click += (_, _) => Submit();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new StackPanel { Margin = new Thickness(24), MinWidth = 300 };
        root.Children.Add(new TextBlock { Text = $"{purpose}には保護者の暗証番号が必要です。", TextWrapping = TextWrapping.Wrap, MaxWidth = 320 });
        root.Children.Add(new TextBlock { Text = "暗証番号", Margin = new Thickness(0, 12, 0, 4) });
        root.Children.Add(pinBox);
        root.Children.Add(errorText);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) =>
        {
            Activate();
            Keyboard.Focus(pinBox);
        };
    }

    public static bool Confirm(AppSettings settings, string purpose, Window? owner = null)
    {
        var dialog = new PinDialog(settings, purpose);
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        return dialog.ShowDialog() == true;
    }

    private void Submit()
    {
        if (settings.VerifyPin(pinBox.Password))
        {
            DialogResult = true;
            return;
        }

        errorText.Text = "暗証番号が違います。";
        pinBox.Clear();
        pinBox.Focus();
    }
}
