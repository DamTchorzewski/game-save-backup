using System.Reflection;

using Microsoft.Extensions.Logging;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Application.Watcher;
using SaveVault.Domain.Games;
using SaveVault.Domain.Guard;
using SaveVault.Infrastructure.Platform;
using SaveVault.Infrastructure.Settings;
using SaveVault.Storage;

namespace SaveVault.Infrastructure.Watcher;

/// <summary>
/// The watcher's work, one poll at a time: read the processes, update the play sessions, back up what is due, and
/// tell the app. Settings are re-read when the file changes; games are re-scanned hourly while nothing is played.
/// </summary>
public sealed partial class WatcherEngine(
    AppPaths paths,
    Func<IGameScanner> scanners,
    Func<string, GuardOptions, ISaveStore> openStore,
    IProcessList processes,
    INotifier notifier,
    TimeProvider time,
    ILogger<WatcherEngine> logger,
    Func<string, Cloud.CloudTarget, CancellationToken, Task<Storage.Sync.SyncResult>>? sync = null)
{
    private static readonly TimeSpan SyncRetryEvery = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan RescanEvery = TimeSpan.FromHours(1);
    private static readonly TimeSpan HeartbeatEvery = TimeSpan.FromMinutes(5);

    private readonly SettingsFile _settingsFile = new(paths.Settings);
    private readonly WatcherStatusFile _statusFile = new(paths.WatcherStatus);
    private readonly List<WatcherActivity> _activity = [];
    private DateTime _settingsWritten;
    private AppSettings _settings = new();
    private ISaveStore? _store;
    private GameMatcher _matcher = new([]);
    private PlayTracker? _tracker;
    private DateTimeOffset _scanned;
    private DateTimeOffset _heartbeat;
    private DateTimeOffset _started;
    private bool _syncDue;
    private DateTimeOffset _syncTried;

    public TimeSpan PollInterval => _settings.ToWatcherOptions().PollInterval;

    public int WatchedGames => _matcher.Count;

    public IEnumerable<DetectedGame> Playing => _tracker?.Running ?? [];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _started = time.GetUtcNow();
        var previous = _statusFile.Load();
        _activity.AddRange(previous?.Activity ?? []);
        LoadSettings(force: true);
        await ScanAsync(previous?.LastScheduled, cancellationToken).ConfigureAwait(false);
        Record(ActivityKind.Started, "SaveVault", $"Watching {Format(_matcher.Count, "game")}.");
    }

    /// <summary>One poll. Never throws for a failed backup; that is recorded and the watcher goes on.</summary>
    public async Task TickAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (LoadSettings(force: false) || (now - _scanned >= RescanEvery && !Playing.Any()))
        {
            await ScanAsync(_tracker?.LastScheduled, cancellationToken).ConfigureAwait(false);
        }

        var events = _tracker!.Update(_matcher.Match(processes.Current()), now);
        foreach (var e in events)
        {
            switch (e)
            {
                case GameStarted started:
                    Record(ActivityKind.Started, started.Game.Title, "Playing; the save will be backed up after it closes.");
                    break;
                case GameStopped stopped:
                    Record(ActivityKind.Stopped, stopped.Game.Title, $"Closed after {Duration(stopped.PlayedFor)}.");
                    break;
                case BackupDue due:
                    await BackupAsync(due, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }

        // Sync after backups, and retry a failed sync now and then, never while a game runs.
        if (_syncDue && !Playing.Any() && (events.Count > 0 || now - _syncTried >= SyncRetryEvery))
        {
            await SyncAsync(now, cancellationToken).ConfigureAwait(false);
        }

        if (events.Count > 0 || now - _heartbeat >= HeartbeatEvery)
        {
            WriteStatus(now);
        }
    }

    private async Task SyncAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        _syncTried = now;
        if (sync is null || _settings.Clouds.Count == 0 || !_settings.SyncAfterBackup)
        {
            _syncDue = false;
            return;
        }

        // Every place in turn: what one brings down from another computer goes up to the next.
        var failed = false;
        foreach (var target in _settings.Clouds)
        {
            try
            {
                var result = await sync(_settings.VaultFolder ?? paths.DefaultVault, target, cancellationToken).ConfigureAwait(false);
                Record(ActivityKind.Synced, "Cloud", (result.Uploaded == 0 && result.Downloaded == 0
                    ? "Up to date"
                    : $"Synced: {result.Uploaded} up, {result.Downloaded} down") + $" ({target.Location}).");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed = true;
                Record(ActivityKind.SyncFailed, "Cloud",
                    $"The sync with {target.Location} failed and will be retried: {ex.Message}");
            }
        }

        _syncDue = failed;
    }

    private async Task BackupAsync(BackupDue due, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _store!.BackupAsync(due.Game, SnapshotReason.Automatic, cancellationToken)
                .ConfigureAwait(false);
            if (result.Unchanged)
            {
                return;
            }

            _syncDue = true;

            if (result.Snapshot.Guard == GuardVerdict.Suspicious)
            {
                var finding = result.Snapshot.GuardFindings[0];
                var message = $"Kept but flagged: {finding.File ?? "the saves"} {finding.Message}. Your last good snapshot is untouched.";
                Record(ActivityKind.Suspicious, due.Game.Title, message, result.Snapshot.Id);
                Notify($"{due.Game.Title}: the save looks damaged", message);
                LogSuspicious(logger, due.Game.Title, finding.Rule);
            }
            else
            {
                Record(ActivityKind.BackedUp, due.Game.Title, Trigger(due.Trigger), result.Snapshot.Id);
            }
        }
        catch (Exception ex) when (ex is VaultException or IOException or UnauthorizedAccessException)
        {
            Record(ActivityKind.Failed, due.Game.Title, "The backup failed: " + ex.Message);
            Notify($"{due.Game.Title}: the backup failed", ex.Message);
            LogFailed(logger, ex, due.Game.Title);
        }
    }

    private async Task ScanAsync(DateTimeOffset? lastScheduled, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        // A scanner per scan: the parsed manifest (tens of MB) is garbage once the games are known.
        var result = await scanners().RunAsync(new ScanOptions(IncludeUninstalled: false), cancellationToken)
            .ConfigureAwait(false);
        var games = result.Games.Where(g => g.HasSaves).ToList();
        _matcher = new GameMatcher(games);
        var options = _settings.ToWatcherOptions();
        if (_tracker is null || _tracker.LastScheduled != (lastScheduled ?? _tracker.LastScheduled))
        {
            _tracker = new PlayTracker(games, options, lastScheduled, now);
        }
        else
        {
            _tracker.UpdateGames(games);
        }

        _scanned = now;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    /// <summary>Re-reads settings.json when it changed; true when the tracker must be rebuilt.</summary>
    private bool LoadSettings(bool force)
    {
        var written = File.Exists(_settingsFile.Path) ? File.GetLastWriteTimeUtc(_settingsFile.Path) : DateTime.MinValue;
        if (!force && written == _settingsWritten)
        {
            return false;
        }

        _settingsWritten = written;
        var previous = _settings;
        _settings = _settingsFile.Load();
        _store = openStore(_settings.VaultFolder ?? paths.DefaultVault, _settings.ToGuardOptions());
        if (!force && previous.ToWatcherOptions() != _settings.ToWatcherOptions() && _tracker is not null)
        {
            // New timing rules: sessions start over (a running game is seen again on this poll).
            _tracker = new PlayTracker([], _settings.ToWatcherOptions(), _tracker.LastScheduled, time.GetUtcNow());
            return true;
        }

        return force;
    }

    private void Notify(string title, string body)
    {
        if (_settings.Notifications)
        {
            notifier.Notify(title, body);
        }
    }

    private void Record(ActivityKind kind, string title, string message, string? snapshotId = null)
    {
        _activity.Insert(0, new WatcherActivity(time.GetUtcNow(), kind, title, message, snapshotId));
        if (_activity.Count > WatcherStatusFile.ActivityLimit)
        {
            _activity.RemoveRange(WatcherStatusFile.ActivityLimit, _activity.Count - WatcherStatusFile.ActivityLimit);
        }
    }

    public void WriteStatus(DateTimeOffset now)
    {
        _heartbeat = now;
        _statusFile.Save(new WatcherStatus
        {
            ProcessId = Environment.ProcessId,
            Version = typeof(WatcherEngine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion.Split('+')[0] ?? "",
            Started = _started,
            Heartbeat = now,
            Playing = [.. Playing.Select(g => g.Title)],
            WatchedGames = _matcher.Count,
            LastScheduled = _tracker?.LastScheduled,
            Activity = [.. _activity],
        });
    }

    private static string Trigger(BackupTrigger trigger) => trigger switch
    {
        BackupTrigger.AfterExit => "Backed up after the game closed.",
        BackupTrigger.WhilePlaying => "Backed up while playing.",
        _ => "Backed up on schedule.",
    };

    private static string Duration(TimeSpan span) => span.TotalHours >= 1
        ? $"{(int)span.TotalHours} h {span.Minutes} min"
        : $"{Math.Max(1, (int)span.TotalMinutes)} min";

    private static string Format(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Guard flagged a snapshot of {Title}: {Rule}")]
    private static partial void LogSuspicious(ILogger logger, string title, GuardRule rule);

    [LoggerMessage(Level = LogLevel.Error, Message = "Backup of {Title} failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, string title);
}
