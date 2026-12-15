using SaveVault.Application.Saves;
using SaveVault.Domain.Games;

namespace SaveVault.Application.Watcher;

/// <summary>When the watcher backs up.</summary>
public sealed record WatcherOptions
{
    public static WatcherOptions Default { get; } = new();

    /// <summary>How often the process list is read.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Back up a game after it closes.</summary>
    public bool AfterExit { get; init; } = true;

    /// <summary>How long after the game closes: games often finish writing their saves after the window is gone.</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Also back up while the game runs, this often; null: never (no disk work during play).</summary>
    public TimeSpan? WhilePlaying { get; init; }

    /// <summary>Back up every game that is not running, this often; null: never.</summary>
    public TimeSpan? Schedule { get; init; }
}

/// <summary>Why the watcher backs up a game.</summary>
public enum BackupTrigger
{
    AfterExit,
    WhilePlaying,
    Schedule,
}

/// <summary>Something the watcher noticed or wants done.</summary>
public abstract record WatcherEvent(DetectedGame Game);

public sealed record GameStarted(DetectedGame Game) : WatcherEvent(Game);

public sealed record GameStopped(DetectedGame Game, TimeSpan PlayedFor) : WatcherEvent(Game);

public sealed record BackupDue(DetectedGame Game, BackupTrigger Trigger) : WatcherEvent(Game);

/// <summary>
/// Turns polls of the running games into start, stop and backup events. Pure: the caller gives the time, so every
/// timing rule is tested without waiting.
/// </summary>
public sealed class PlayTracker
{
    private readonly WatcherOptions _options;
    private readonly Dictionary<string, (DetectedGame Game, DateTimeOffset Since, DateTimeOffset LastBackup)> _running =
        new(StringComparer.Ordinal);

    private readonly Dictionary<string, (DetectedGame Game, DateTimeOffset StoppedAt)> _closing =
        new(StringComparer.Ordinal);

    private IReadOnlyList<DetectedGame> _games;

    public PlayTracker(IReadOnlyList<DetectedGame> games, WatcherOptions options, DateTimeOffset? lastScheduled,
        DateTimeOffset now)
    {
        _games = games;
        _options = options;
        LastScheduled = lastScheduled ?? now;
    }

    /// <summary>When the schedule last ran; kept by the caller across restarts.</summary>
    public DateTimeOffset LastScheduled { get; private set; }

    public IEnumerable<DetectedGame> Running => _running.Values.Select(r => r.Game);

    /// <summary>A new scan's games; sessions in progress continue.</summary>
    public void UpdateGames(IReadOnlyList<DetectedGame> games) => _games = games;

    public IReadOnlyList<WatcherEvent> Update(IReadOnlyList<DetectedGame> runningNow, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(runningNow);
        var events = new List<WatcherEvent>();
        var keys = runningNow.ToDictionary(GameKey.Of, StringComparer.Ordinal);

        foreach (var (key, game) in keys)
        {
            if (!_running.ContainsKey(key))
            {
                // Started again before its after-exit backup: that backup waits for the next exit.
                _closing.Remove(key);
                _running[key] = (game, now, now);
                events.Add(new GameStarted(game));
            }
        }

        foreach (var key in _running.Keys.Where(k => !keys.ContainsKey(k)).ToList())
        {
            var session = _running[key];
            _running.Remove(key);
            events.Add(new GameStopped(session.Game, now - session.Since));
            if (_options.AfterExit)
            {
                _closing[key] = (session.Game, now);
            }
        }

        foreach (var (key, closing) in _closing.ToList())
        {
            if (now - closing.StoppedAt >= _options.SettleDelay)
            {
                _closing.Remove(key);
                events.Add(new BackupDue(closing.Game, BackupTrigger.AfterExit));
            }
        }

        if (_options.WhilePlaying is { } every)
        {
            foreach (var (key, session) in _running.ToList())
            {
                if (now - session.LastBackup >= every)
                {
                    _running[key] = session with { LastBackup = now };
                    events.Add(new BackupDue(session.Game, BackupTrigger.WhilePlaying));
                }
            }
        }

        if (_options.Schedule is { } schedule && now - LastScheduled >= schedule)
        {
            LastScheduled = now;
            foreach (var game in _games.Where(g => g.HasSaves && !_running.ContainsKey(GameKey.Of(g))
                                                   && !_closing.ContainsKey(GameKey.Of(g))))
            {
                events.Add(new BackupDue(game, BackupTrigger.Schedule));
            }
        }

        return events;
    }
}
