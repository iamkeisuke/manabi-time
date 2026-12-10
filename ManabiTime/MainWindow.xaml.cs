using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace ManabiTime;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch stopwatch = new();
    private TimeSpan duration;

    public MainWindow()
    {
        InitializeComponent();
        timer.Tick += Timer_Tick;
    }

    private void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(MinutesInput.Text, out int minutes) || minutes < 1 || minutes > 1440)
        {
            MessageBox.Show(this, "ゲームの時間は1〜1440分で入力してください。", "時間の確認",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        duration = TimeSpan.FromMinutes(minutes);
        MinutesInput.IsEnabled = false;
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        stopwatch.Restart();
        UpdateDisplay();
        timer.Start();
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        StopTimer();
        StatusText.Text = "タイマーを止めました。";
        RemainingText.Text = "";
    }

    private void Timer_Tick(object? sender, EventArgs e) => UpdateDisplay();

    private void UpdateDisplay()
    {
        TimerProgress progress = TimerProgress.Calculate(duration, stopwatch.Elapsed);
        RemainingText.Text = $"のこり {progress.RemainingMinutes}分";

        if (progress.IsFinished)
        {
            StopTimer();
            StatusText.Text = "ゲームの時間が終わったよ。おつかれさま！";
        }
        else if (progress.IsWarning)
        {
            StatusText.Text = "もうすぐ学びの時間だよ。ゲームの区切りをつけよう。";
        }
        else
        {
            StatusText.Text = "ゲームの時間を楽しもう。";
        }
    }

    private void StopTimer()
    {
        timer.Stop();
        stopwatch.Stop();
        MinutesInput.IsEnabled = true;
        StartButton.IsEnabled = true;
        StopButton.IsEnabled = false;
    }
}
