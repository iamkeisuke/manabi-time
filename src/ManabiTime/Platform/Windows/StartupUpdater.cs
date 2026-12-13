using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using ManabiTime.Diagnostics;
using ManabiTime.Updates;
using Microsoft.Win32;

namespace ManabiTime.Platform.Windows;

internal static class StartupUpdater
{
    public const string SetupMutexName = @"Local\ManabiTime.Setup";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F1C8A52-3D4B-4C1E-9A7F-2B5D8E0C4A91}_is1";
    private const string PublicKeyResource = "ManabiTime.UpdatePublicKey.pem";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan InstallerReadyTimeout = TimeSpan.FromSeconds(8);

    public static async Task<bool> TryStartAsync(CancellationToken cancellationToken)
    {
        string? stagedInstaller = null;
        bool handedOff = false;
        try
        {
            Assembly assembly = typeof(StartupUpdater).Assembly;
            using Stream? keyStream = assembly.GetManifestResourceStream(PublicKeyResource);
            if (keyStream is null || GetInstalledDirectory() is not { } installDirectory)
            {
                return false;
            }

            string stagingDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ManabiTime", "updates");
            stagedInstaller = Path.Combine(stagingDirectory, "pending-setup.exe");
            if (Directory.Exists(stagingDirectory))
            {
                File.Delete(stagedInstaller);
            }

            using var reader = new StreamReader(keyStream);
            using var publicKey = RSA.Create();
            publicKey.ImportFromPem(reader.ReadToEnd());
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            using var check = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            check.CancelAfter(CheckTimeout);
            Version version = assembly.GetName().Version ?? throw new InvalidDataException("The installed version is missing.");
            UpdatePackage? update = await UpdatePackage.FindAsync(http, publicKey, version, check.Token).ConfigureAwait(false);
            if (update is null)
            {
                return false;
            }

            using var download = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            download.CancelAfter(DownloadTimeout);
            Directory.CreateDirectory(stagingDirectory);
            await using (var file = new FileStream(stagedInstaller, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 64 * 1024, useAsync: true))
            {
                await update.DownloadAsync(http, file, download.Token).ConfigureAwait(false);
            }

            string readyName = $@"Local\ManabiTime.UpdateReady.{Guid.NewGuid():N}";
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, readyName);
            var start = new ProcessStartInfo(stagedInstaller)
            {
                UseShellExecute = false,
                WorkingDirectory = installDirectory,
                ArgumentList =
                {
                    "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-",
                    $"/UPDATEFROMPID={Environment.ProcessId}", $"/UPDATEREADY={readyName}", $"/DIR={installDirectory}"
                }
            };
            // Deny writes and replacement between hashing the installer and starting it.
            using (var installer = new FileStream(stagedInstaller, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                await update.VerifyAsync(installer, download.Token).ConfigureAwait(false);
                download.Token.ThrowIfCancellationRequested();
                if (IsSetupRunning())
                {
                    return false;
                }

                using Process process = Process.Start(start) ?? throw new IOException("Could not start the update installer.");
            }

            int result = await Task.Run(() =>
                WaitHandle.WaitAny([ready, cancellationToken.WaitHandle], InstallerReadyTimeout)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (result != 0)
            {
                throw new IOException("The update installer did not signal that it was ready.");
            }

            handedOff = true;
            LocalLog.Shared.Write("UpdateInstallerStarted", new { Version = update.Version.ToString(3) });
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            LocalLog.Shared.Write("UpdateFailed", new { Error = "Timeout" });
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
            or SecurityException or CryptographicException or JsonException or ArgumentException or FormatException or Win32Exception)
        {
            LocalLog.Shared.Write("UpdateFailed", new { Error = ex.GetType().Name, ex.Message });
            return false;
        }
        finally
        {
            if (!handedOff && stagedInstaller is not null && File.Exists(stagedInstaller))
            {
                try
                {
                    File.Delete(stagedInstaller);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    LocalLog.Shared.Write("UpdateCleanupFailed", new { Error = ex.GetType().Name });
                }
            }
        }
    }

    public static bool IsSetupRunning()
    {
        if (!Mutex.TryOpenExisting(SetupMutexName, out Mutex? setup))
        {
            return false;
        }

        setup.Dispose();
        return true;
    }

    private static string? GetInstalledDirectory()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        if (key?.GetValue("Inno Setup: App Path") is not string directory || !Path.IsPathFullyQualified(directory))
        {
            return null;
        }

        return string.Equals(Environment.ProcessPath, Path.GetFullPath(Path.Combine(directory, "ManabiTime.exe")),
            StringComparison.OrdinalIgnoreCase) ? directory : null;
    }
}
