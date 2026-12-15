using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using SaveVault.Storage;
using SaveVault.Storage.Sync;

namespace SaveVault.Infrastructure.Cloud;

/// <summary>
/// The rclone binary: one pinned release, downloaded from rclone.org on first use and checked against the SHA-256
/// sums published with that release, which are compiled in here (ADR 0008). A newer rclone comes with a SaveVault
/// update, never on its own.
/// </summary>
public sealed class RcloneTool(string toolsFolder)
{
    public const string Version = "1.76.1";

    private static readonly Dictionary<string, string> Sums = new(StringComparer.Ordinal)
    {
        ["windows-amd64"] = "dd427474e0cdb8bf1461c742340c893f153ec7bede92e5c1c80659248ec1dfa8",
        ["windows-arm64"] = "66b5f01604aa913284689a6b0c1111523c4d8317d47650232cf995a9fe50f805",
        ["linux-amd64"] = "76e009a1d5d9325eeec3f9e0f6140c48f7b06a8cc66cec4d8ce8f1024ffa6c31",
        ["linux-arm64"] = "3eef4b7ed3f71f9d8c37ab63939caafb35f61441819bb91c53b4ce5c1181c698",
    };

    public static string Platform =>
        (OperatingSystem.IsWindows() ? "windows" : "linux") + "-" +
        (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "amd64");

    private static string ExecutableName => OperatingSystem.IsWindows() ? "rclone.exe" : "rclone";

    public string Executable => Path.Combine(toolsFolder, "rclone", Version, ExecutableName);

    public bool IsInstalled => File.Exists(Executable);

    public static Uri DownloadUri(string platform) =>
        new($"https://downloads.rclone.org/v{Version}/rclone-v{Version}-{platform}.zip");

    /// <summary>Downloads, checks and unpacks rclone if it is not there yet.</summary>
    /// <exception cref="InvalidDataException">The download does not match the pinned checksum; nothing is kept.</exception>
    public async Task<string> EnsureAsync(HttpClient http, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (IsInstalled)
        {
            return Executable;
        }

        var platform = Platform;
        using var response = await http.GetAsync(DownloadUri(platform), HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? 0;
        using var zip = new MemoryStream();
        await using (var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                zip.Write(buffer, 0, read);
                if (total > 0)
                {
                    progress?.Report((double)zip.Length / total);
                }
            }
        }

        Install(zip.ToArray(), platform);
        return Executable;
    }

    /// <summary>Checks the archive against the pinned sum and unpacks only the rclone binary.</summary>
    internal void Install(byte[] archive, string platform)
    {
        var sum = Convert.ToHexStringLower(SHA256.HashData(archive));
        if (!Sums.TryGetValue(platform, out var expected) || sum != expected)
        {
            throw new InvalidDataException(
                $"The rclone download does not match the checksum of rclone {Version} ({platform}); it was not used.");
        }

        using var reader = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        var entry = reader.Entries.Single(e => e.Name == ExecutableName);
        var folder = Path.GetDirectoryName(Executable)!;
        Directory.CreateDirectory(folder);
        var temp = Executable + ".tmp";
        entry.ExtractToFile(temp, overwrite: true);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        File.Move(temp, Executable, overwrite: true);
    }
}

/// <summary>
/// rclone's remote-control server (<c>rclone rcd</c>) on a random local port with a random login, for the length of
/// one sync. It reads the user's own rclone config, so remotes set up with <c>rclone config</c> work as they are.
/// </summary>
public sealed class RcloneDaemon : IAsyncDisposable
{
    private readonly Process _process;
    private readonly HttpClient _http;

    private RcloneDaemon(Process process, HttpClient http)
    {
        _process = process;
        _http = http;
    }

    public static async Task<RcloneDaemon> StartAsync(string executable, CancellationToken cancellationToken)
    {
        var port = FreePort();
        var user = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var pass = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var argument in (string[])["rcd", "--rc-addr", $"127.0.0.1:{port}", "--rc-user", user, "--rc-pass", pass,
                     "--log-level", "ERROR"])
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new IOException("rclone did not start.");
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        var http = new HttpClient
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            Timeout = Timeout.InfiniteTimeSpan,
        };
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{pass}")));
        var daemon = new RcloneDaemon(process, http);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await daemon.CallAsync("rc/noop", new JsonObject(), cancellationToken).ConfigureAwait(false);
                return daemon;
            }
            catch (HttpRequestException) when (attempt < 50 && !process.HasExited)
            {
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await daemon.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    /// <summary>Calls an rc command; an rclone error becomes an <see cref="RcloneException"/>.</summary>
    public async Task<JsonObject> CallAsync(string command, JsonObject input, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync(command, input, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var json = string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text) as JsonObject ?? [];
        if (!response.IsSuccessStatusCode)
        {
            throw new RcloneException(json["error"]?.GetValue<string>() ?? response.ReasonPhrase ?? "rclone failed",
                response.StatusCode);
        }

        return json;
    }

    public async Task<IReadOnlyList<string>> ListRemotesAsync(CancellationToken cancellationToken)
    {
        var result = await CallAsync("config/listremotes", new JsonObject(), cancellationToken).ConfigureAwait(false);
        return [.. (result["remotes"]?.AsArray() ?? []).Select(r => r!.GetValue<string>()).Order(StringComparer.Ordinal)];
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await CallAsync("core/quit", new JsonObject(), cancel.Token).ConfigureAwait(false);
                await _process.WaitForExitAsync(cancel.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or RcloneException)
        {
            // It is killed below.
        }
        finally
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }

            _process.Dispose();
            _http.Dispose();
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

public sealed class RcloneException(string message, HttpStatusCode status) : IOException(message)
{
    public HttpStatusCode Status { get; } = status;

    public bool IsNotFound => Status == HttpStatusCode.NotFound
        || Message.Contains("not found", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A folder on any rclone remote ("gdrive:SaveVault"), through a running <see cref="RcloneDaemon"/>.</summary>
public sealed class RcloneRemote(RcloneDaemon daemon, string fs) : IRemoteStore, IDisposable
{
    private readonly string _staging = Directory.CreateTempSubdirectory("savevault-rclone-").FullName;

    public string Name => fs;

    public async Task<IReadOnlyList<RemoteFile>> ListAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await daemon.CallAsync("operations/list", new JsonObject
            {
                ["fs"] = fs,
                ["remote"] = "",
                ["opt"] = new JsonObject { ["recurse"] = true, ["filesOnly"] = true, ["noModTime"] = true, ["noMimeType"] = true },
            }, cancellationToken).ConfigureAwait(false);
            return [.. (result["list"]?.AsArray() ?? []).Select(item =>
                new RemoteFile(item!["Path"]!.GetValue<string>(), item["Size"]?.GetValue<long>() ?? 0))];
        }
        catch (RcloneException ex) when (ex.IsNotFound)
        {
            return [];
        }
    }

    public async Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var name = Guid.NewGuid().ToString("N");
        try
        {
            await daemon.CallAsync("operations/copyfile", new JsonObject
            {
                ["srcFs"] = fs,
                ["srcRemote"] = path,
                ["dstFs"] = _staging,
                ["dstRemote"] = name,
            }, cancellationToken).ConfigureAwait(false);
            return await File.ReadAllBytesAsync(Path.Combine(_staging, name), cancellationToken).ConfigureAwait(false);
        }
        catch (RcloneException ex) when (ex.IsNotFound)
        {
            return null;
        }
        finally
        {
            File.Delete(Path.Combine(_staging, name));
        }
    }

    public async Task WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        var name = Guid.NewGuid().ToString("N");
        var staged = Path.Combine(_staging, name);
        await File.WriteAllBytesAsync(staged, bytes, cancellationToken).ConfigureAwait(false);
        try
        {
            await daemon.CallAsync("operations/copyfile", new JsonObject
            {
                ["srcFs"] = _staging,
                ["srcRemote"] = name,
                ["dstFs"] = fs,
                ["dstRemote"] = path,
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(staged);
        }
    }

    public async Task DeleteAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await daemon.CallAsync("operations/deletefile", new JsonObject { ["fs"] = fs, ["remote"] = path },
                cancellationToken).ConfigureAwait(false);
        }
        catch (RcloneException ex) when (ex.IsNotFound)
        {
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_staging, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
