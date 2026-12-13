using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ManabiTime.Updates;

internal sealed record UpdatePackage(Version Version, long Size, byte[] Sha256)
{
    private const string Releases = "https://github.com/iamkeisuke/manabi-time/releases";
    private const int MaxManifestBytes = 8 * 1024;
    private const long MaxInstallerBytes = 256 * 1024 * 1024;
    private const string PackageName = "ManabiTime-Setup-win-x64";

    public static async Task<UpdatePackage?> FindAsync(
        HttpClient http, RSA publicKey, Version currentVersion, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.GetAsync(
            $"{Releases}/latest/download/manabi-time-update.json", HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        byte[] buffer = new byte[MaxManifestBytes + 1];
        int length = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, cancellationToken).ConfigureAwait(false);
        if (length > MaxManifestBytes)
        {
            throw new InvalidDataException("Update manifest exceeds the size limit.");
        }

        var envelope = JsonSerializer.Deserialize<SignedManifest>(buffer.AsSpan(0, length));
        if (envelope?.Manifest is not { } manifest || envelope.Signature is not { } signature
            || publicKey.KeySize < 3072
            || !publicKey.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
        {
            throw new InvalidDataException("Update manifest signature is invalid.");
        }

        var data = JsonSerializer.Deserialize<Manifest>(manifest);
        if (data?.Package != PackageName || !Version.TryParse(data.Version, out Version? version)
            || version.Build < 0 || version.Revision >= 0 || version.ToString(3) != data.Version
            || data.Size is <= 0 or > MaxInstallerBytes || data.Sha256?.Length != 64)
        {
            throw new InvalidDataException("Update manifest contains invalid package metadata.");
        }

        byte[] hash = Convert.FromHexString(data.Sha256);
        Version installed = new(currentVersion.Major, currentVersion.Minor, Math.Max(0, currentVersion.Build));
        return version > installed ? new UpdatePackage(version, data.Size, hash) : null;
    }

    public async Task DownloadAsync(HttpClient http, Stream destination, CancellationToken cancellationToken)
    {
        string version = Version.ToString(3);
        using HttpResponseMessage response = await http.GetAsync(
            $"{Releases}/download/v{version}/ManabiTime-Setup-{version}.exe",
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != Size)
        {
            throw new InvalidDataException("Update installer size does not match the manifest.");
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        byte[] buffer = new byte[64 * 1024];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
        {
            total += read;
            if (total > Size)
            {
                throw new InvalidDataException("Update installer exceeds the signed size.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        if (total != Size)
        {
            throw new InvalidDataException("Update installer was not completely downloaded.");
        }
    }

    public async Task VerifyAsync(Stream installer, CancellationToken cancellationToken)
    {
        if (installer.Length != Size
            || !CryptographicOperations.FixedTimeEquals(
                await SHA256.HashDataAsync(installer, cancellationToken).ConfigureAwait(false), Sha256))
        {
            throw new InvalidDataException("Update installer does not match the signed manifest.");
        }
    }

    private sealed record SignedManifest(
        [property: JsonPropertyName("manifest")] byte[] Manifest,
        [property: JsonPropertyName("signature")] byte[] Signature);

    private sealed record Manifest(
        [property: JsonPropertyName("package")] string Package,
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("sha256")] string Sha256);
}
