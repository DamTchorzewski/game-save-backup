using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SaveVault.Infrastructure.Watcher;

/// <summary>What happened, for the app's activity list and notifications.</summary>
public enum ActivityKind
{
    Started,
    Stopped,
    BackedUp,
    Suspicious,
    Failed,
    Synced,
    SyncFailed,
}

public sealed record WatcherActivity(DateTimeOffset Time, ActivityKind Kind, string Title, string Message,
    string? SnapshotId = null);

/// <summary>
/// What the watcher tells the app (docs/watcher.md): written on every event and every few minutes, never on a poll,
/// so a running game sees no disk writes from it.
/// </summary>
public sealed record WatcherStatus
{
    public int ProcessId { get; init; }

    public string Version { get; init; } = "";

    public DateTimeOffset Started { get; init; }

    public DateTimeOffset Heartbeat { get; init; }

    public IReadOnlyList<string> Playing { get; init; } = [];

    public int WatchedGames { get; init; }

    public DateTimeOffset? LastScheduled { get; init; }

    /// <summary>Newest first, at most <see cref="WatcherStatusFile.ActivityLimit"/>.</summary>
    public IReadOnlyList<WatcherActivity> Activity { get; init; } = [];
}

[JsonSerializable(typeof(WatcherStatus))]
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
internal sealed partial class WatcherStatusJson : JsonSerializerContext;

/// <summary>watcher.json in the data folder.</summary>
public sealed class WatcherStatusFile(string path)
{
    public const int ActivityLimit = 50;

    /// <summary>A watcher that wrote nothing for this long is taken as stopped, even if its process id is reused.</summary>
    public static readonly TimeSpan Stale = TimeSpan.FromMinutes(12);

    public string Path { get; } = path;

    public WatcherStatus? Load()
    {
        try
        {
            return File.Exists(Path)
                ? JsonSerializer.Deserialize(File.ReadAllText(Path), WatcherStatusJson.Default.WatcherStatus)
                : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save(WatcherStatus status)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(status, WatcherStatusJson.Default.WatcherStatus));
        File.Move(temp, Path, overwrite: true);
    }

    /// <summary>True when the status names a live watcher process that wrote recently.</summary>
    public static bool IsAlive(WatcherStatus? status, DateTimeOffset now)
    {
        if (status is null || now - status.Heartbeat > Stale)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(status.ProcessId);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
