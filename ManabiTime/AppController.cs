using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ManabiTime;

// Owns the tray icon, the play timer and the learning flow for the resident app.
internal sealed class AppController : IDisposable
{
    private readonly SettingsStore store;
    private readonly Forms.NotifyIcon trayIcon;
    private readonly Forms.ToolStripMenuItem statusItem = new() { Enabled = false };
    private readonly Forms.ToolStripMenuItem settingsItem = new("設定を変更...");
    private readonly Forms.ToolStripMenuItem startItem = new("タイマーを開始");
    private readonly Forms.ToolStripMenuItem stopItem = new("タイマーを止める...");
    private readonly Forms.ToolStripMenuItem exitItem = new("学びタイムを終了...");
    private readonly DispatcherTimer tickTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch stopwatch = new();
    private AppSettings settings;
    private LearningWindow? learningWindow;
    private WarningWindow? warningWindow;
    private bool warningShown;
    private bool dialogOpen;

    public AppController(SettingsStore store, AppSettings settings)
    {
        this.store = store;
        this.settings = settings;

        settingsItem.Click += (_, _) => RunMenuAction(ChangeSettings);
        startItem.Click += (_, _) => RunMenuAction(StartTimer);
        stopItem.Click += (_, _) => RunMenuAction(StopTimerWithPin);
        exitItem.Click += (_, _) => RunMenuAction(ExitWithPin);

        var menu = new Forms.ContextMenuStrip();
        menu.Items.AddRange([statusItem, new Forms.ToolStripSeparator(), settingsItem, startItem, stopItem,
            new Forms.ToolStripSeparator(), exitItem]);
        menu.Opening += (_, _) => UpdateStatus();

        trayIcon = new Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            ContextMenuStrip = menu,
            Visible = true
        };
        trayIcon.DoubleClick += (_, _) => RunMenuAction(ChangeSettings);
        tickTimer.Tick += (_, _) => OnTick();
    }

    private bool IsRunning => tickTimer.IsEnabled;

    public void StartTimer()
    {
        if (learningWindow is not null)
        {
            return;
        }

        CloseWarning();
        warningShown = false;
        stopwatch.Restart();
        tickTimer.Start();
        UpdateStatus();
    }

    public void ShowRunningNotice() =>
        trayIcon.ShowBalloonTip(3000, "学びタイム", "学びタイムは動いています。右クリックで設定を変更できます。", Forms.ToolTipIcon.Info);

    public void Dispose()
    {
        tickTimer.Stop();
        CloseWarning();
        learningWindow?.ForceClose();
        learningWindow = null;
        trayIcon.Visible = false;
        trayIcon.Dispose();
    }

    private static System.Drawing.Icon LoadIcon()
    {
        string? exe = Environment.ProcessPath;
        return (exe is null ? null : System.Drawing.Icon.ExtractAssociatedIcon(exe)) ?? System.Drawing.SystemIcons.Application;
    }

    // Let the tray menu close before showing modal windows, and never stack two dialogs.
    private void RunMenuAction(Action action) =>
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            if (dialogOpen)
            {
                return;
            }

            dialogOpen = true;
            try
            {
                action();
            }
            finally
            {
                dialogOpen = false;
                UpdateStatus();
            }
        });

    private bool ConfirmParent(string purpose, Window? owner = null) => PinDialog.Confirm(settings, purpose, owner);

    private void ChangeSettings()
    {
        if (learningWindow is not null || !ConfirmParent("設定の変更"))
        {
            return;
        }

        bool wasRunning = IsRunning;
        stopwatch.Stop();
        var window = new SettingsWindow(settings);
        if (window.ShowDialog() == true && window.Result is { } updated)
        {
            store.Save(updated);
            settings = updated;
            StartTimer();
        }
        else if (wasRunning)
        {
            stopwatch.Start();
        }
    }

    private void StopTimerWithPin()
    {
        if (IsRunning && ConfirmParent("タイマーの停止"))
        {
            StopTimer();
        }
    }

    private void StopTimer()
    {
        tickTimer.Stop();
        stopwatch.Reset();
        CloseWarning();
        UpdateStatus();
    }

    private void ExitWithPin()
    {
        if (ConfirmParent("学びタイムの終了", learningWindow))
        {
            Application.Current.Shutdown();
        }
    }

    private void OnTick()
    {
        TimerProgress progress = TimerProgress.Calculate(TimeSpan.FromMinutes(settings.PlayMinutes), stopwatch.Elapsed);
        if (progress.IsFinished)
        {
            StopTimer();
            ShowLearning();
            return;
        }

        if (progress.IsWarning && !warningShown)
        {
            warningShown = true;
            warningWindow = new WarningWindow(progress.RemainingMinutes);
            warningWindow.Closed += (_, _) => warningWindow = null;
            warningWindow.Show();
        }

        UpdateStatus();
    }

    private void ShowLearning()
    {
        var session = LearningSession.Create(settings.Operation, settings.QuestionCount);
        learningWindow = new LearningWindow(session, owner => ConfirmParent("学習の中止", owner));
        learningWindow.Finished += outcome =>
        {
            learningWindow = null;
            if (outcome == LearningOutcome.Completed)
            {
                StartTimer();
            }

            UpdateStatus();
        };
        learningWindow.Show();
        UpdateStatus();
    }

    private void CloseWarning()
    {
        warningWindow?.Close();
        warningWindow = null;
    }

    private void UpdateStatus()
    {
        string status;
        if (learningWindow is not null)
        {
            status = "学習中";
        }
        else if (IsRunning)
        {
            TimerProgress progress = TimerProgress.Calculate(TimeSpan.FromMinutes(settings.PlayMinutes), stopwatch.Elapsed);
            status = $"のこり {progress.RemainingMinutes} 分";
        }
        else
        {
            status = "停止中";
        }

        statusItem.Text = $"学びタイム：{status}";
        trayIcon.Text = statusItem.Text;
        settingsItem.Enabled = learningWindow is null;
        startItem.Enabled = learningWindow is null && !IsRunning;
        stopItem.Enabled = IsRunning;
    }
}
