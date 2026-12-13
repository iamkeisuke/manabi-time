using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ManabiTime.Learning;
using ManabiTime.Platform.Windows;
using ManabiTime.Text;

namespace ManabiTime.Presentation;

internal enum LearningOutcome
{
    Completed,
    CancelledByParent
}

public partial class LearningWindow : Window
{
    private static readonly TimeSpan CompletionDisplayTime = TimeSpan.FromSeconds(4);

    private readonly DispatcherTimer returnTimer = new() { Interval = CompletionDisplayTime };
    private readonly LearningSession session;
    private readonly Func<Window, bool> verifyParent;
    private readonly bool exitOnCompletion;
    private readonly List<ScreenCoverWindow> screenCovers = [];
    private bool allowClose;
    private int displayVersion;
    private LearningUnit? shownPassageUnit;

    internal LearningWindow(LearningSession session, Func<Window, bool> verifyParent, bool exitOnCompletion)
    {
        this.session = session;
        this.verifyParent = verifyParent;
        this.exitOnCompletion = exitOnCompletion;
        InitializeComponent();
        returnTimer.Tick += (_, _) => Finish(LearningOutcome.Completed);
        StateChanged += (_, _) => KeepVisible();
        Loaded += (_, _) =>
        {
            ShowScreenCovers();
            Activate();
        };

        Furigana.Apply(LearningTitleText, ChildMessages.LearningTitle);
        Furigana.Apply(CompleteTitleText, ChildMessages.CompleteTitle);
        Furigana.Apply(CancelLearningButton, ChildMessages.ParentCancelLearning);
        Furigana.Apply(CompletionButton, exitOnCompletion ? ChildMessages.ExitApp : ChildMessages.ReturnToGame);
        ShowCurrentQuestion();
    }

    internal event Action<LearningOutcome>? Finished;

    // Used by the app when exiting or when Windows ends the session.
    public void ForceClose()
    {
        returnTimer.Stop();
        allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!allowClose)
        {
            e.Cancel = true;
            if (LearningPanel.Visibility == Visibility.Visible)
            {
                Furigana.Apply(AnswerFeedbackText, ChildMessages.CannotCloseLearning);
            }
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        HideScreenCovers();
        base.OnClosed(e);
    }

    private void KeepVisible()
    {
        if (!allowClose && WindowState != WindowState.Maximized)
        {
            WindowState = WindowState.Maximized;
            Activate();
        }
    }

    private void ShowScreenCovers()
    {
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

    private async void ShowCurrentQuestion()
    {
        int version = ++displayVersion;
        UpdateQuestionProgress();
        AnswerFeedbackText.Inlines.Clear();
        AnswerButtons.Children.Clear();

        Task<LearningUnit> unitTask = session.CurrentUnitTask;
        if (!unitTask.IsCompleted)
        {
            PassagePanel.Visibility = Visibility.Collapsed;
            InstructionText.Visibility = Visibility.Collapsed;
            QuestionText.FontSize = 24;
            Furigana.Apply(QuestionText, ChildMessages.Preparing);
            try
            {
                await unitTask;
            }
            catch (OperationCanceledException)
            {
            }

            if (version != displayVersion || allowClose)
            {
                return;
            }
        }

        LearningUnit unit = session.CurrentUnit;
        ChoiceQuestion question = session.CurrentQuestion;
        bool isMath = unit.Kind == QuestionKind.Math;

        if (unit.Passage is null)
        {
            PassagePanel.Visibility = Visibility.Collapsed;
        }
        else if (!ReferenceEquals(unit, shownPassageUnit))
        {
            Furigana.Apply(PassageTitleText, unit.Title ?? "");
            Furigana.Apply(PassageText, unit.Passage);
            PassageScroll.ScrollToTop();
            PassagePanel.Visibility = Visibility.Visible;
        }

        shownPassageUnit = unit.Passage is null ? null : unit;
        InstructionText.Visibility = question.Instruction is null ? Visibility.Collapsed : Visibility.Visible;
        Furigana.Apply(InstructionText, question.Instruction ?? "");
        QuestionText.FontSize = isMath ? 36 : 26;
        Furigana.Apply(QuestionText, question.Prompt);

        for (int i = 0; i < question.Choices.Count; i++)
        {
            var button = new Button
            {
                Tag = i,
                FontSize = isMath ? 24 : 22,
                Padding = new Thickness(24, 14, 24, 14),
                Margin = new Thickness(8),
                MinWidth = 120,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            Furigana.Apply(button, question.Choices[i]);
            button.Click += AnswerButton_Click;
            AnswerButtons.Children.Add(button);
        }
    }

    private void UpdateQuestionProgress() =>
        Furigana.Apply(QuestionProgressText,
            ChildMessages.Progress(Math.Min(session.CompletedCount + 1, session.QuestionCount), session.QuestionCount));

    private void AnswerButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int choiceIndex })
        {
            throw new InvalidOperationException("回答の値を読み取れません。");
        }

        switch (session.SubmitAnswer(choiceIndex))
        {
            case AnswerResult.Incorrect:
                UpdateQuestionProgress();
                Furigana.Apply(AnswerFeedbackText, ChildMessages.Incorrect);
                break;
            case AnswerResult.Correct:
                ShowCurrentQuestion();
                Furigana.Apply(AnswerFeedbackText, ChildMessages.Correct);
                break;
            case AnswerResult.Completed:
                LearningPanel.Visibility = Visibility.Collapsed;
                CompletePanel.Visibility = Visibility.Visible;
                Furigana.Apply(CompletionText, ChildMessages.Completed(session.QuestionCount, exitOnCompletion));
                returnTimer.Start();
                break;
        }
    }

    private void CompletionButton_Click(object sender, RoutedEventArgs e) => Finish(LearningOutcome.Completed);

    private void CancelLearningButton_Click(object sender, RoutedEventArgs e)
    {
        if (verifyParent(this))
        {
            Finish(LearningOutcome.CancelledByParent);
        }
    }

    private void Finish(LearningOutcome outcome)
    {
        if (allowClose)
        {
            return;
        }

        ForceClose();
        Finished?.Invoke(outcome);
    }
}
