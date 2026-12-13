using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ManabiTime.Configuration;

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
