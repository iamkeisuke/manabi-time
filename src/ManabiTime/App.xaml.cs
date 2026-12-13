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

        StartupOptions options = StartupOptions.Parse(e.Args);
        if (!options.FromSetup && StartupUpdater.IsSetupRunning())
        {
            Shutdown();
            return;
        }

        if (!TryBecomeSingleInstance(options.LearnNow))
        {
            return;
        }

        loggingStarted = true;
        LocalLog.Shared.WriteFailed += OnLogWriteFailed;
        var store = new SettingsStore(SettingsStore.DefaultPath);
        AppSettings? settings = LoadSettings(store);
        LocalLog.Shared.SetMaxSizeMiB(settings?.LogMaxSizeMiB ?? LocalLog.DefaultMaxSizeMiB);
        if (options.IsUpdateResult)
        {
            LocalLog.Shared.Write(options.UpdateFailed ? "UpdateInstallFailed" : "UpdateInstalled", new { });
        }
        else if (options.ShouldCheckForUpdate && await StartUpdateAsync())
        {
            return;
        }

        settings ??= SetUpFirstSettings(store);
        if (settings is null)
        {
            Shutdown();
            return;
        }

        LocalLog.Shared.Write("AppStarted", new { options.LearnNow });
        controller = new AppController(store, settings);
        _ = controller.CheckAiAsync(notify: true);
        if (options.LearnNow)
        {
            controller.StartLearning(exitOnCompletion: true);
        }
        else
        {
            controller.StartTimer();
        }

        activateWait = ThreadPool.RegisterWaitForSingleObject(activateEvent!,
            (_, _) => Dispatcher.BeginInvoke(() => controller?.ShowRunningNotice()),
            null, Timeout.Infinite, executeOnlyOnce: false);
    }

    // Returns false (and shuts down) when another instance is already running; that instance is asked to show itself.
    private bool TryBecomeSingleInstance(bool learnNow)
    {
        instanceMutex = new Mutex(true, MutexName, out bool isFirstInstance);
        activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        if (isFirstInstance)
        {
            return true;
        }

        if (learnNow)
        {
            MessageBox.Show("学びタイムはすでに起動しています。通知領域から終了してから、もう一度実行してください。",
                "学びタイム", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(1);
            return false;
        }

        activateEvent.Set();
        Shutdown();
        return false;
    }

    // Returns true when startup must stop: the installer took over, or the app is already exiting.
    private async Task<bool> StartUpdateAsync()
    {
        using var cancellation = new CancellationTokenSource();
        updateCancellation = cancellation;
        bool started = await StartupUpdater.TryStartAsync(cancellation.Token);
        updateCancellation = null;
        if (cancellation.IsCancellationRequested)
        {
            return true;
        }

        if (started)
        {
            Shutdown();
            return true;
        }

        return false;
    }

    // Returns null when the parent closes the first-run settings without saving.
    private static AppSettings? SetUpFirstSettings(SettingsStore store)
    {
        var window = new SettingsWindow(null);
        if (window.ShowDialog() != true || window.Result is not { } settings)
        {
            return null;
        }

        store.Save(settings);
        return settings;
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
