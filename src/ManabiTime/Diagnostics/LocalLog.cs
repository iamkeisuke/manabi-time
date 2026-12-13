using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ManabiTime.Diagnostics;

internal sealed class LocalLog(string directory, int maxSizeMiB = LocalLog.DefaultMaxSizeMiB)
{
    public const int DefaultMaxSizeMiB = 20;
    private const int FileCount = 4;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private readonly object gate = new();
    private long maxBytes = ToBytes(maxSizeMiB);
    private bool failureReported;

    public static LocalLog Shared { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ManabiTime", "logs"));

    public string DirectoryPath { get; } = directory;
    public event Action<string>? WriteFailed;

    public void SetMaxSizeMiB(int size)
    {
        long bytes = ToBytes(size);
        Execute(() =>
        {
            maxBytes = bytes;
            Trim(0);
        });
    }

    public void Write(string eventName, object details)
    {
        byte[] entry = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            Timestamp = DateTimeOffset.Now,
            Event = eventName,
            Details = details
        }, JsonOptions) + "\n");
        Execute(() =>
        {
            if (entry.LongLength > maxBytes)
            {
                throw new IOException("A log entry exceeds the total log capacity.");
            }

            Directory.CreateDirectory(DirectoryPath);
            string current = FilePath(0);
            long currentBytes = Length(current);
            // Large entries stay intact; the total limit takes precedence over the rotation target.
            if (currentBytes > 0 && currentBytes + entry.LongLength > Math.Max(1, maxBytes / FileCount))
            {
                File.Delete(FilePath(FileCount - 1));
                for (int i = FileCount - 2; i >= 0; i--)
                {
                    if (File.Exists(FilePath(i)))
                    {
                        File.Move(FilePath(i), FilePath(i + 1), overwrite: true);
                    }
                }
            }

            Trim(entry.LongLength);
            using var stream = new FileStream(current, FileMode.Append, FileAccess.Write, FileShare.Read);
            stream.Write(entry);
            stream.Flush(flushToDisk: true);
        });
    }

    private void Execute(Action action)
    {
        string? failure = null;
        lock (gate)
        {
            try
            {
                action();
                failureReported = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.TraceError("Local log write failed ({0}): {1}", ex.GetType().Name, DirectoryPath);
                if (!failureReported)
                {
                    failureReported = true;
                    failure = $"ログを保存できませんでした（{ex.GetType().Name}）。保存先: {DirectoryPath}。空き容量やアクセス権、ログの容量上限を確認してください。タイマー・学習は継続します。";
                }
            }
        }

        if (failure is not null)
        {
            WriteFailed?.Invoke(failure);
        }
    }

    private void Trim(long incomingBytes)
    {
        long total = Enumerable.Range(0, FileCount).Sum(i => Length(FilePath(i)));
        for (int i = FileCount - 1; i >= 0 && total + incomingBytes > maxBytes; i--)
        {
            string path = FilePath(i);
            long length = Length(path);
            File.Delete(path);
            total -= length;
        }
    }

    private string FilePath(int index) => Path.Combine(DirectoryPath, index == 0 ? "app.jsonl" : $"app.{index}.jsonl");

    private static long Length(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

    private static long ToBytes(int size) => size > 0
        ? size * 1024L * 1024L
        : throw new ArgumentOutOfRangeException(nameof(size), "Log capacity must be positive.");
}
