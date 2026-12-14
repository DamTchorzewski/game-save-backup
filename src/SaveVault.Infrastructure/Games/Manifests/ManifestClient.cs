using System.Net;
using System.Net.Http.Headers;

using Microsoft.Extensions.Logging;

using SaveVault.Application.Games;

using AppManifest = SaveVault.Application.Games.Manifest;

namespace SaveVault.Infrastructure.Games.Manifests;

/// <summary>
/// Downloads the Ludusavi manifest and keeps it in the cache folder (ADR 0003): at most one request a day, with the
/// stored ETag so an unchanged manifest costs a 304; offline, the cached copy is used; never shipped with the app.
/// The file is replaced atomically, so a broken download never destroys the last good copy.
/// </summary>
public sealed partial class ManifestClient(
    HttpClient http,
    string cacheFolder,
    TimeProvider time,
    ILogger<ManifestClient> logger) : IManifestSource, IDisposable
{
    public static readonly Uri DefaultUrl =
        new("https://raw.githubusercontent.com/mtkennerly/ludusavi-manifest/refs/heads/data/data/manifest.yaml");

    public static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private (DateTime Written, long Length, AppManifest Manifest)? _parsed;

    public Uri Url { get; init; } = DefaultUrl;

    public string ManifestFile => Path.Combine(cacheFolder, "manifest.yaml");

    private string ETagFile => Path.Combine(cacheFolder, "manifest.etag");

    /// <summary>Touched after every successful check; its time says when to ask again.</summary>
    private string CheckedFile => Path.Combine(cacheFolder, "manifest.checked");

    public async Task<AppManifest> GetAsync(bool refresh, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (refresh || IsDue())
            {
                await UpdateAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!File.Exists(ManifestFile))
            {
                return AppManifest.Empty;
            }

            var written = File.GetLastWriteTimeUtc(ManifestFile);
            var length = new FileInfo(ManifestFile).Length;
            if (_parsed is { } cached && cached.Written == written && cached.Length == length)
            {
                return cached.Manifest;
            }

            using var reader = new StreamReader(ManifestFile);
            var manifest = new AppManifest(ManifestParser.Parse(reader));
            _parsed = (written, length, manifest);
            return manifest;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private bool IsDue() =>
        !File.Exists(ManifestFile) || !File.Exists(CheckedFile)
                                   || time.GetUtcNow().UtcDateTime - File.GetLastWriteTimeUtc(CheckedFile) >= CheckInterval;

    private async Task UpdateAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(cacheFolder);
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        var hasCopy = File.Exists(ManifestFile);
        if (hasCopy && File.Exists(ETagFile)
                    && EntityTagHeaderValue.TryParse(await File.ReadAllTextAsync(ETagFile, cancellationToken)
                        .ConfigureAwait(false), out var etag))
        {
            request.Headers.IfNoneMatch.Add(etag);
        }

        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotModified && hasCopy)
            {
                MarkChecked();
                return;
            }

            response.EnsureSuccessStatusCode();
            var temp = ManifestFile + ".download";
            await using (var target = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await response.Content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                await target.FlushAsync(cancellationToken).ConfigureAwait(false);
                target.Flush(flushToDisk: true);
            }

            // Only a manifest that parses replaces the cached one.
            using (var reader = new StreamReader(temp))
            {
                _ = ManifestParser.Parse(reader);
            }

            File.Move(temp, ManifestFile, overwrite: true);
            if (response.Headers.ETag is { } newTag)
            {
                await File.WriteAllTextAsync(ETagFile, newTag.ToString(), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                File.Delete(ETagFile);
            }

            MarkChecked();
            var bytes = new FileInfo(ManifestFile).Length;
            LogDownloaded(logger, bytes);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
                                       || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Offline or a bad download: keep working with the cached copy, try again on the next scan.
            LogUpdateFailed(logger, hasCopy, ex);
            File.Delete(ManifestFile + ".download");
        }
    }

    private void MarkChecked()
    {
        File.WriteAllBytes(CheckedFile, []);
        File.SetLastWriteTimeUtc(CheckedFile, time.GetUtcNow().UtcDateTime);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Downloaded the Ludusavi manifest ({Bytes} bytes)")]
    private static partial void LogDownloaded(ILogger logger, long bytes);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Could not update the Ludusavi manifest; using the cached copy: {HasCopy}")]
    private static partial void LogUpdateFailed(ILogger logger, bool hasCopy, Exception exception);
}
