using System.IO;
using System.Windows;
using ManabiTime.Configuration;
using ManabiTime.Diagnostics;
using ManabiTime.Platform.Windows;
using ManabiTime.Presentation;

namespace ManabiTime;

public partial class App : Application
{
    private const string MutexName = @"Local\ManabiTime.SingleInstance";
    private const string ActivateEventName = @"Local\ManabiTime.Activate";

    private Mutex? instanceMutex;
    private EventWaitHandle? activateEvent;
    private RegisteredWaitHandle? activateWait;
    private AppController? controller;
    private bool loggingStarted;
    private CancellationTokenSource? updateCancellation;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool learnNow = e.Args.Contains("--learn-now", StringComparer.Ordinal);
        bool afterUpdate = e.Args.Contains("--after-update", StringComparer.Ordinal);
        bool updateFailed = e.Args.Contains("--update-failed", StringComparer.Ordinal);
        bool fromSetup = afterUpdate || updateFailed || e.Args.Contains("--from-setup", StringComparer.Ordinal);
        if (!fromSetup && StartupUpdater.IsSetupRunning())
        {
            Shutdown();
            return;
        }

        instanceMutex = new Mutex(true, MutexName, out bool isFirstInstance);
        activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        if (!isFirstInstance)
        {
            if (learnNow)
            {
                MessageBox.Show("学びタイムはすでに起動しています。通知領域から終了してから、もう一度実行してください。",
                    "学びタイム", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(1);
                return;
            }

            activateEvent.Set();
            Shutdown();
            return;
        }

        loggingStarted = true;
        LocalLog.Shared.WriteFailed += OnLogWriteFailed;
        var store = new SettingsStore(SettingsStore.DefaultPath);
        AppSettings? settings = LoadSettings(store);
        LocalLog.Shared.SetMaxSizeMiB(settings?.LogMaxSizeMiB ?? LocalLog.DefaultMaxSizeMiB);
        if (afterUpdate || updateFailed)
        {
            LocalLog.Shared.Write(updateFailed ? "UpdateInstallFailed" : "UpdateInstalled", new { });
        }
        else if (!fromSetup && !learnNow && !e.Args.Contains("--skip-update", StringComparer.Ordinal))
        {
            using var cancellation = new CancellationTokenSource();
            updateCancellation = cancellation;
            bool started = await StartupUpdater.TryStartAsync(cancellation.Token);
            updateCancellation = null;
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            if (started)
            {
                Shutdown();
                return;
            }
        }

        if (settings is null)
        {
            var window = new SettingsWindow(null);
            if (window.ShowDialog() != true || window.Result is null)
            {
                Shutdown();
                return;
            }

            settings = window.Result;
            store.Save(settings);
        }

        LocalLog.Shared.Write("AppStarted", new { LearnNow = learnNow });
        controller = new AppController(store, settings);
        _ = controller.CheckAiAsync(notify: true);
        if (learnNow)
        {
            controller.StartLearning(exitOnCompletion: true);
        }
        else
        {
            controller.StartTimer();
        }

        activateWait = ThreadPool.RegisterWaitForSingleObject(activateEvent,
            (_, _) => Dispatcher.BeginInvoke(() => controller?.ShowRunningNotice()),
            null, Timeout.Infinite, executeOnlyOnce: false);
    }

    // Windows sign-out or shutdown must never be blocked by the learning screen.
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        CleanUp();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (loggingStarted)
        {
            LocalLog.Shared.Write("AppStopped", new { e.ApplicationExitCode });
            LocalLog.Shared.WriteFailed -= OnLogWriteFailed;
        }

        CleanUp();
        base.OnExit(e);
    }

    private static AppSettings? LoadSettings(SettingsStore store)
    {
        try
        {
            return store.Load();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            LocalLog.Shared.Write("SettingsLoadFailed", new { Error = ex.GetType().Name });
            MessageBox.Show(
                $"設定ファイルを読み込めませんでした。もう一度設定してください。\n\n{store.FilePath}\n{ex.Message}",
                "学びタイム", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    private void OnLogWriteFailed(string message) => Dispatcher.BeginInvoke(() =>
    {
        if (controller is not null)
        {
            controller.ShowLogWarning(message);
        }
        else
        {
            MessageBox.Show(message, "学びタイム：ログの保存に失敗しました",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    });

    private void CleanUp()
    {
        updateCancellation?.Cancel();
        activateWait?.Unregister(null);
        activateWait = null;
        controller?.Dispose();
        controller = null;
        activateEvent?.Dispose();
        activateEvent = null;
        if (instanceMutex is not null)
        {
            try
            {
                instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not owned (second instance); nothing to release.
            }

            instanceMutex.Dispose();
            instanceMutex = null;
        }
    }
}
