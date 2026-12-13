using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ManabiTime.Diagnostics;
using ManabiTime.Learning;
using ManabiTime.Learning.Ai;
using AiEndpointValidator = ManabiTime.Learning.Ai.AiEndpoint;

namespace ManabiTime.Configuration;

internal sealed record AppSettings(
    [property: JsonRequired] int PlayMinutes,
    int Level,
    int QuestionCount,
    string PinSalt,
    string PinHash)
{
    public const int MinPlayMinutes = 1;
    public const int MaxPlayMinutes = 1440;
    public const int DefaultReadingQuestionsPerPassage = 3;

    // Added after the first release; older settings files load with these defaults.
    public QuestionMix Mix { get; init; } = QuestionMix.MathOnly;
    public ReadingCountUnit ReadingCount { get; init; } = ReadingCountUnit.PerQuestion;
    public int ReadingQuestionsPerPassage { get; init; } = DefaultReadingQuestionsPerPassage;
    public string? AiEndpoint { get; init; }
    public string? AiDeployment { get; init; }
    public int LogMaxSizeMiB { get; init; } = LocalLog.DefaultMaxSizeMiB;

    public bool HasAiEndpoint => AiEndpoint is not null && AiDeployment is not null;

    public AiConnection? CreateAiConnection(string? apiKey) =>
        HasAiEndpoint && !string.IsNullOrEmpty(apiKey) ? new AiConnection(AiEndpoint!, AiDeployment!, apiKey) : null;

    public static AppSettings Create(int playMinutes, int level, int questionCount, string pin)
    {
        (string salt, string hash) = PinHasher.Hash(pin);
        return new AppSettings(playMinutes, level, questionCount, salt, hash).Validated();
    }

    public AppSettings WithPin(string pin)
    {
        (string salt, string hash) = PinHasher.Hash(pin);
        return (this with { PinSalt = salt, PinHash = hash }).Validated();
    }

    public bool VerifyPin(string pin) => PinHasher.Verify(pin, PinSalt, PinHash);

    public AppSettings Validated()
    {
        if (PlayMinutes is < MinPlayMinutes or > MaxPlayMinutes
            || QuestionCount is < LearningSession.MinQuestions or > LearningSession.MaxQuestions
            || !DifficultyLevel.IsValid(Level)
            || Mix is null
            || !Mix.IsValid
            || !Enum.IsDefined(ReadingCount)
            || ReadingQuestionsPerPassage is < QuestionPlanner.MinReadingQuestionsPerPassage or > QuestionPlanner.MaxReadingQuestionsPerPassage
            || LogMaxSizeMiB < 1
            || (AiEndpoint is not null && (!AiEndpointValidator.TryNormalize(AiEndpoint, out string endpoint) || endpoint != AiEndpoint))
            || (AiDeployment is not null && !AiEndpointValidator.IsValidDeployment(AiDeployment))
            || string.IsNullOrEmpty(PinSalt)
            || string.IsNullOrEmpty(PinHash))
        {
            throw new InvalidDataException("Settings contain out-of-range values.");
        }

        return this;
    }
}

internal static class PinHasher
{
    private const int Iterations = 100_000;

    public static bool IsValidFormat(string pin) => pin.Length is >= 4 and <= 8 && pin.All(char.IsAsciiDigit);

    public static (string Salt, string Hash) Hash(string pin)
    {
        if (!IsValidFormat(pin))
        {
            throw new ArgumentException("PIN must be 4-8 digits.", nameof(pin));
        }

        byte[] salt = RandomNumberGenerator.GetBytes(16);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(Derive(pin, salt)));
    }

    public static bool Verify(string pin, string salt, string hash)
    {
        if (!IsValidFormat(pin))
        {
            return false;
        }

        byte[] expected = Convert.FromBase64String(hash);
        return CryptographicOperations.FixedTimeEquals(Derive(pin, Convert.FromBase64String(salt)), expected);
    }

    private static byte[] Derive(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, 32);
}

// Stores only the settings needed to run the timer and to reach Azure OpenAI; the API key is not stored here.
internal sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ManabiTime", "settings.json");

    public string FilePath { get; } = path;

    public AppSettings? Load()
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        try
        {
            AppSettings settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions)
                ?? throw new InvalidDataException("Settings file is empty.");
            // Migrate the former immediate-start setting without resetting other preferences.
            if (settings.PlayMinutes == 0)
            {
                settings = settings with { PlayMinutes = AppSettings.MinPlayMinutes };
            }

            return settings.Validated();
        }
        catch (Exception ex) when (ex is JsonException or FormatException or NotSupportedException)
        {
            throw new InvalidDataException("Settings file is invalid.", ex);
        }
    }

    public void Save(AppSettings settings)
    {
        string directory = Path.GetDirectoryName(FilePath)
            ?? throw new InvalidOperationException("Settings path has no directory.");
        Directory.CreateDirectory(directory);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings.Validated(), JsonOptions));
        File.Move(temp, FilePath, overwrite: true);
    }
}
