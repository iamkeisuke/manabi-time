using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ManabiTime;

public partial class MainWindow : Window
{
    private static readonly TimeSpan CompletionDisplayTime = TimeSpan.FromSeconds(4);

    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer returnTimer = new() { Interval = CompletionDisplayTime };
    private readonly Stopwatch stopwatch = new();
    private TimeSpan duration;
    private CalculationOperation operation;
    private int questionCount;
    private LearningSession? learningSession;
    private readonly List<ScreenCoverWindow> screenCovers = [];

    public MainWindow()
    {
        InitializeComponent();
        timer.Tick += (_, _) => UpdateDisplay();
        returnTimer.Tick += (_, _) => ReturnToGame();
        Closed += (_, _) => HideScreenCovers();
        StateChanged += (_, _) => KeepLearningScreenVisible();

        Furigana.Apply(StatusText, ChildMessages.Ready);
        Furigana.Apply(LearningTitleText, ChildMessages.LearningTitle);
        Furigana.Apply(CompleteTitleText, ChildMessages.CompleteTitle);
        Furigana.Apply(CancelLearningButton, ChildMessages.ParentCancelLearning);
        Furigana.Apply(ReturnToGameButton, ChildMessages.ReturnToGame);
        Furigana.Apply(ParentStopButton, ChildMessages.ParentStop);
        Furigana.Apply(CloseNoticeText, ChildMessages.CannotCloseTimer);
    }

    private void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(MinutesInput.Text, out int minutes) || minutes < 1 || minutes > 1440)
        {
            MessageBox.Show(this, "ゲームの時間は1〜1440分で入力してください。", "時間の確認",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!int.TryParse(QuestionCountInput.Text, out int count) || count < 1 || count > 20)
        {
            MessageBox.Show(this, "問題の数は1〜20問で入力してください。", "問題の数の確認",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        operation = OperationInput.SelectedIndex switch
        {
            0 => CalculationOperation.Addition,
            1 => CalculationOperation.Subtraction,
            _ => throw new InvalidOperationException("計算の種類が選択されていません。")
        };
        questionCount = count;
        duration = TimeSpan.FromMinutes(minutes);
        StartTimer();
    }

    private bool IsLearningScreenShown =>
        LearningPanel.Visibility == Visibility.Visible || CompletePanel.Visibility == Visibility.Visible;

    // Closing is only allowed after a caregiver stops the timer or learning.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (IsLearningScreenShown)
        {
            e.Cancel = true;
            if (LearningPanel.Visibility == Visibility.Visible)
            {
                Furigana.Apply(AnswerFeedbackText, ChildMessages.CannotCloseLearning);
            }
        }
        else if (timer.IsEnabled)
        {
            e.Cancel = true;
            CloseNoticeText.Visibility = Visibility.Visible;
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
        }

        base.OnClosing(e);
    }

    private void KeepLearningScreenVisible()
    {
        if (IsLearningScreenShown && WindowState != WindowState.Maximized)
        {
            WindowState = WindowState.Maximized;
            Activate();
        }
    }

    private void StartTimer()
    {
        learningSession = null;
        MinutesInput.IsEnabled = false;
        OperationInput.IsEnabled = false;
        QuestionCountInput.IsEnabled = false;
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        stopwatch.Restart();
        UpdateDisplay();
        timer.Start();
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        StopTimer();
        Furigana.Apply(StatusText, ChildMessages.TimerStopped);
        RemainingText.Inlines.Clear();
    }

    private void UpdateDisplay()
    {
        TimerProgress progress = TimerProgress.Calculate(duration, stopwatch.Elapsed);
        Furigana.Apply(RemainingText, ChildMessages.Remaining(progress.RemainingMinutes));

        if (progress.IsFinished)
        {
            StopTimer();
            ShowLearningScreen();
        }
        else
        {
            Furigana.Apply(StatusText, progress.IsWarning ? ChildMessages.Warning : ChildMessages.Playing);
        }
    }

    private void ShowLearningScreen()
    {
        learningSession = LearningSession.Create(operation, questionCount);
        TimerPanel.Visibility = Visibility.Collapsed;
        LearningPanel.Visibility = Visibility.Visible;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;
        ShowScreenCovers();
        Activate();
        ShowCurrentQuestion();
    }

    private void ShowScreenCovers()
    {
        HideScreenCovers();
        IntPtr learningMonitor = NativeMethods.GetMonitorForWindow(new WindowInteropHelper(this).Handle);
        foreach ((IntPtr monitor, ScreenRect bounds) in NativeMethods.GetMonitors())
        {
            if (monitor == learningMonitor)
            {
                continue;
            }

            var cover = new ScreenCoverWindow(bounds);
            cover.Show();
            screenCovers.Add(cover);
        }
    }

    private void HideScreenCovers()
    {
        foreach (ScreenCoverWindow cover in screenCovers)
        {
            cover.CloseCover();
        }

        screenCovers.Clear();
    }

    private void ShowCurrentQuestion()
    {
        LearningSession session = learningSession
            ?? throw new InvalidOperationException("学習の設定が見つかりません。");
        CalculationQuestion question = session.CurrentQuestion;
        UpdateQuestionProgress(session);
        QuestionText.Text = $"{question.Left} {question.Operation.Symbol()} {question.Right} = ?";
        AnswerFeedbackText.Inlines.Clear();
        AnswerButtons.Children.Clear();

        foreach (int choice in question.Choices)
        {
            var button = new Button
            {
                Content = choice.ToString(),
                Tag = choice,
                FontSize = 24,
                Padding = new Thickness(24, 14, 24, 14),
                Margin = new Thickness(8),
                MinWidth = 120
            };
            button.Click += AnswerButton_Click;
            AnswerButtons.Children.Add(button);
        }
    }

    private void UpdateQuestionProgress(LearningSession session) =>
        Furigana.Apply(QuestionProgressText,
            ChildMessages.Progress(session.CompletedCount + 1, session.QuestionCount));

    private void AnswerButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int answer })
        {
            throw new InvalidOperationException("回答の値を読み取れません。");
        }

        LearningSession session = learningSession
            ?? throw new InvalidOperationException("学習の設定が見つかりません。");

        switch (session.SubmitAnswer(answer))
        {
            case AnswerResult.Incorrect:
                UpdateQuestionProgress(session);
                Furigana.Apply(AnswerFeedbackText, ChildMessages.Incorrect);
                break;
            case AnswerResult.Correct:
                ShowCurrentQuestion();
                Furigana.Apply(AnswerFeedbackText, ChildMessages.Correct);
                break;
            case AnswerResult.Completed:
                LearningPanel.Visibility = Visibility.Collapsed;
                CompletePanel.Visibility = Visibility.Visible;
                Furigana.Apply(CompletionText, ChildMessages.Completed(session.QuestionCount));
                returnTimer.Start();
                break;
        }
    }

    private void ReturnToGameButton_Click(object sender, RoutedEventArgs e) => ReturnToGame();

    // Hides the app so the game is visible again and starts the next play period with the same settings.
    private void ReturnToGame()
    {
        returnTimer.Stop();
        ShowTimerPanel();
        WindowState = WindowState.Minimized;
        StartTimer();
    }

    private void ParentStopButton_Click(object sender, RoutedEventArgs e)
    {
        returnTimer.Stop();
        StopTimer();
        ShowTimerPanel();
        learningSession = null;
        Furigana.Apply(StatusText, ChildMessages.LearningEnded);
        RemainingText.Inlines.Clear();
    }

    private void ShowTimerPanel()
    {
        HideScreenCovers();
        LearningPanel.Visibility = Visibility.Collapsed;
        CompletePanel.Visibility = Visibility.Collapsed;
        TimerPanel.Visibility = Visibility.Visible;
        Topmost = false;
        ResizeMode = ResizeMode.CanResize;
        WindowState = WindowState.Normal;
    }

    private void StopTimer()
    {
        timer.Stop();
        stopwatch.Stop();
        CloseNoticeText.Visibility = Visibility.Collapsed;
        StopButton.IsEnabled = false;
        MinutesInput.IsEnabled = true;
        OperationInput.IsEnabled = true;
        QuestionCountInput.IsEnabled = true;
        StartButton.IsEnabled = true;
    }
}
