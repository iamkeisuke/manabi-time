using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ManabiTime.Diagnostics;

namespace ManabiTime.Configuration;

internal sealed record ReadingThemes(
    [property: JsonPropertyName("story")] string[] Story,
    [property: JsonPropertyName("expository")] string[] Expository)
{
    public const string FileName = "reading-themes.json";

    public static ReadingThemes? Load(string path, LocalLog log)
    {
        try
        {
            ReadingThemes? themes = JsonSerializer.Deserialize<ReadingThemes>(File.ReadAllText(path));
            if (themes is null || !IsValid(themes.Story) || !IsValid(themes.Expository))
            {
                throw new JsonException("Both story and expository must contain nonblank, unique themes.");
            }

            return themes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write("ReadingThemesLoadFailed", new { Path = path, Error = ex.Message });
            return null;
        }
    }

    private static bool IsValid(string[]? themes) =>
        themes is { Length: > 0 }
        && themes.All(theme => !string.IsNullOrWhiteSpace(theme))
        && themes.Select(theme => theme.Trim()).Distinct(StringComparer.Ordinal).Count() == themes.Length;
}
