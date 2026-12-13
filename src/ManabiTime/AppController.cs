using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using ManabiTime.Configuration;
using ManabiTime.Diagnostics;
using ManabiTime.Learning;
using ManabiTime.Learning.Ai;
using ManabiTime.Platform.Windows;
using ManabiTime.Presentation;
using ManabiTime.Timing;
using Forms = System.Windows.Forms;

namespace ManabiTime;

// Owns the tray icon, the play timer and the learning flow for the resident app.
internal sealed class AppController : IDisposable
{
    private readonly SettingsStore store;
    private readonly Forms.NotifyIcon trayIcon;
    private readonly Forms.ToolStripMenuItem statusItem = new() { Enabled = false };
    private readonly Forms.ToolStripMenuItem aiStatusItem = new() { Enabled = false };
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
    private AiStatus aiStatus = AiStatus.Checking;
    private int aiCheckVersion;
    private PreparedLearning? prepared;

    public AppController(SettingsStore store, AppSettings settings)
    {
        this.store = store;
        this.settings = settings;

        settingsItem.Click += (_, _) => RunMenuAction(ChangeSettings);
        startItem.Click += (_, _) => RunMenuAction(StartTimer);
        stopItem.Click += (_, _) => RunMenuAction(StopTimerWithPin);
        exitItem.Click += (_, _) => RunMenuAction(ExitWithPin);

        var menu = new Forms.ContextMenuStrip();
        menu.Items.AddRange([statusItem, aiStatusItem, new Forms.ToolStripSeparator(), settingsItem, startItem, stopItem,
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
        DiscardPreparedLearning();
        warningShown = false;
        stopwatch.Restart();
        tickTimer.Start();
        UpdateStatus();
    }

    public void ShowRunningNotice() =>
        trayIcon.ShowBalloonTip(3000, "学びタイム", "学びタイムは動いています。右クリックで設定を変更できます。", Forms.ToolTipIcon.Info);

    public void ShowLogWarning(string message) =>
        trayIcon.ShowBalloonTip(10000, "学びタイム：ログの保存に失敗しました", message, Forms.ToolTipIcon.Warning);

    // Checks whether AI questions can be used. Problems are shown as a tray notification and in the menu,
    // never as a dialog, so a child playing a game is not interrupted.
    public async Task CheckAiAsync(bool notify)
    {
        int version = ++aiCheckVersion;
        AiConnection? connection = LoadAiConnection(notify);
        if (connection is null)
        {
            return;
        }

        SetAiStatus(AiStatus.Checking, notify: false);
        AiStatus result = await AiStatus.CheckAsync(connection, AiHttp.Client, CancellationToken.None);
        if (version == aiCheckVersion)
        {
            SetAiStatus(result, notify);
        }
    }

    public void Dispose()
    {
        tickTimer.Stop();
        DiscardPreparedLearning();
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
        var window = new SettingsWindow(settings, aiStatus);
        if (window.ShowDialog() == true && window.Result is { } updated)
        {
            store.Save(updated);
            settings = updated;
            LocalLog.Shared.SetMaxSizeMiB(settings.LogMaxSizeMiB);
            StartTimer();
            _ = CheckAiAsync(notify: true);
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
            DiscardPreparedLearning();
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
            StartLearning();
            return;
        }

        if (progress.IsWarning && !warningShown)
        {
            warningShown = true;
            warningWindow = new WarningWindow(progress.RemainingMinutes);
            warningWindow.Closed += (_, _) => warningWindow = null;
            warningWindow.Show();

            // Generating Japanese questions takes a while, so start during the last few minutes of play.
            PrepareLearning();
        }

        UpdateStatus();
    }

    public void StartLearning(bool exitOnCompletion = false)
    {
        StopTimer();
        PrepareLearning();
        PreparedLearning learning = prepared!;
        prepared = null;
        learningWindow = new LearningWindow(learning.Session, owner => ConfirmParent("学習の中止", owner), exitOnCompletion);
        learningWindow.Finished += outcome =>
        {
            learning.Cancellation.Cancel();
            learningWindow = null;
            if (outcome == LearningOutcome.Completed)
            {
                if (exitOnCompletion)
                {
                    Application.Current.Shutdown();
                    return;
                }

                StartTimer();
            }

            UpdateStatus();
        };
        learningWindow.Show();
        UpdateStatus();
    }

    private void PrepareLearning()
    {
        if (prepared is not null)
        {
            return;
        }

        AiConnection? connection = settings.Mix.UsesAi && aiStatus.CanUse ? LoadAiConnection(notify: true) : null;
        var cancellation = new CancellationTokenSource();
        var generator = new QuestionGenerator(
            settings.Level,
            connection is null ? null : new AzureOpenAiClient(AiHttp.Client, connection),
            new Random(),
            cancellation.Token,
            onFailure: ex => Application.Current.Dispatcher.BeginInvoke(() =>
                SetAiStatus(AiStatus.FromFailure(ex), notify: ex.IsConfigurationProblem)),
            onSuccess: () => Application.Current.Dispatcher.BeginInvoke(() =>
            {
                if (aiStatus.Availability != AiAvailability.Available)
                {
                    SetAiStatus(AiStatus.Available, notify: false);
                }
            }));
        IReadOnlyList<PlannedUnit> plan = QuestionPlanner.Plan(
            settings.Mix, settings.QuestionCount, generator.AiEnabled,
            settings.ReadingCount, settings.ReadingQuestionsPerPassage, Random.Shared);
        var session = new LearningSession(plan, generator.CreateAsync, settings.ReadingCount, settings.ReadingQuestionsPerPassage);
        prepared = new PreparedLearning(session, cancellation);
    }

    private void DiscardPreparedLearning()
    {
        // Not disposed: generation tasks may still observe the token after cancellation.
        prepared?.Cancellation.Cancel();
        prepared = null;
    }

    // Returns null (and updates the status) when the endpoint or the API key is not available.
    private AiConnection? LoadAiConnection(bool notify)
    {
        string? key;
        try
        {
            key = settings.HasAiEndpoint ? CredentialStore.Read(CredentialStore.AiKeyTarget) : null;
        }
        catch (Win32Exception ex)
        {
            SetAiStatus(new AiStatus(AiAvailability.Invalid, $"資格情報マネージャーを読み取れませんでした（{ex.Message}）。"), notify);
            return null;
        }

        AiConnection? connection = settings.CreateAiConnection(key);
        if (connection is null)
        {
            SetAiStatus(AiStatus.NotConfigured, notify);
        }

        return connection;
    }

    private void SetAiStatus(AiStatus status, bool notify)
    {
        bool changed = status != aiStatus;
        aiStatus = status;
        UpdateStatus();

        // Not configuring AI is fine as long as no AI questions are selected.
        bool relevant = status.Availability == AiAvailability.Invalid || settings.Mix.UsesAi;
        if (notify && changed && !status.CanUse && relevant)
        {
            trayIcon.ShowBalloonTip(10000, "学びタイム：AIの問題を使えません",
                $"{status.Message} 漢字・読解の問題は使えないため、算数の問題を出します。保護者の方は設定画面で確認してください。",
                Forms.ToolTipIcon.Warning);
        }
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
        aiStatusItem.Text = "AIの問題（漢字・読解）：" + aiStatus.Availability switch
        {
            AiAvailability.Available => "利用できます",
            AiAvailability.Checking => "確認中",
            AiAvailability.Unverified => "未確認（つながれば使います）",
            AiAvailability.Invalid => "利用できません",
            _ => "未設定"
        };
        aiStatusItem.ToolTipText = aiStatus.Message;
        trayIcon.Text = statusItem.Text;
        settingsItem.Enabled = learningWindow is null;
        startItem.Enabled = learningWindow is null && !IsRunning;
        stopItem.Enabled = IsRunning;
    }
}

internal sealed record PreparedLearning(LearningSession Session, CancellationTokenSource Cancellation);
