using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using SaveVault.Application.Games;
using SaveVault.Application.Watcher;
using SaveVault.Domain.Games;
using SaveVault.Domain.Guard;
using SaveVault.Infrastructure.Platform;
using SaveVault.Infrastructure.Saves;
using SaveVault.Infrastructure.Settings;
using SaveVault.Infrastructure.Watcher;

namespace SaveVault.Infrastructure.Tests;

/// <summary>The watcher over a real vault, with a scripted process list and a fake clock.</summary>
public sealed class WatcherEngineTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "savevault-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 20, 0, 0, TimeSpan.Zero));
    private readonly ScriptedProcesses _processes = new();
    private readonly RecordingNotifier _notifier = new();
    private readonly AppPaths _paths;
    private readonly DetectedGame _game;

    public WatcherEngineTests()
    {
        _paths = new AppPaths(Path.Combine(_root, "data"), Path.Combine(_root, "cache"));
        var saves = Path.Combine(_root, "saves");
        Directory.CreateDirectory(saves);
        File.WriteAllBytes(Path.Combine(saves, "slot1.sav"), [.. "GVAS"u8, .. Enumerable.Range(0, 50_000).Select(i => (byte)(1 + (i % 200)))]);
        _game = new DetectedGame("Ember Saga",
            new InstalledGame("Ember Saga", Store.Steam, "Steam", "1", PathText.Normalize(Path.Combine(_root, "games", "Ember Saga"))),
            [new SaveLocation(PathText.Normalize(saves), SaveKind.Save, true)]);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Exe => Path.Combine(_root, "games", "Ember Saga", "ember.exe");

    private readonly List<string> _syncs = [];

    private bool SyncFails { get; set; }

    private WatcherEngine Engine() => new(_paths, () => new OneGame(_game),
        (vault, guard) => new VaultSaveStore(vault, new Storage.VaultOptions { Time = _time }, guard),
        _processes, _notifier, _time, NullLogger<WatcherEngine>.Instance,
        (vault, target, _) =>
        {
            _syncs.Add(target.Location);
            return SyncFails
                ? Task.FromException<Storage.Sync.SyncResult>(new IOException("offline"))
                : Task.FromResult(new Storage.Sync.SyncResult(3, 0, 0, 0, 100, 0, 1));
        });

    private async Task Poll(WatcherEngine engine, TimeSpan after)
    {
        _time.Advance(after);
        await engine.TickAsync(Ct);
    }

    [Fact]
    public async Task A_closed_game_is_backed_up_after_the_delay_and_the_app_is_told()
    {
        var engine = Engine();
        await engine.StartAsync(Ct);
        Assert.Equal(1, engine.WatchedGames);

        _processes.Now = [new RunningProcess(10, "ember", Exe, null)];
        await Poll(engine, TimeSpan.FromSeconds(5));
        Assert.Equal(["Ember Saga"], engine.Playing.Select(g => g.Title));
        Assert.Equal(["Ember Saga"], new WatcherStatusFile(_paths.WatcherStatus).Load()!.Playing);

        _processes.Now = [];
        await Poll(engine, TimeSpan.FromMinutes(30));
        await Poll(engine, TimeSpan.FromSeconds(25));

        var status = new WatcherStatusFile(_paths.WatcherStatus).Load()!;
        Assert.Empty(status.Playing);
        Assert.Equal(Environment.ProcessId, status.ProcessId);
        var backup = status.Activity[0];
        Assert.Equal((ActivityKind.BackedUp, "Ember Saga"), (backup.Kind, backup.Title));
        var history = await new VaultSaveStore(_paths.DefaultVault).ListAsync(Application.Saves.GameKey.Of(_game), Ct);
        Assert.Equal(SnapshotReason.Automatic, Assert.Single(history).Reason);
        Assert.Empty(_notifier.Sent);
    }

    [Fact]
    public async Task A_damaged_save_is_kept_flagged_and_notified()
    {
        var engine = Engine();
        await engine.StartAsync(Ct);
        await PlayAndClose(engine);

        File.WriteAllBytes(Path.Combine(_game.Locations[0].Path, "slot1.sav"), new byte[50_004]);
        await PlayAndClose(engine);

        var status = new WatcherStatusFile(_paths.WatcherStatus).Load()!;
        Assert.Equal(ActivityKind.Suspicious, status.Activity[0].Kind);
        Assert.NotNull(status.Activity[0].SnapshotId);
        Assert.Contains("damaged", Assert.Single(_notifier.Sent).Title, StringComparison.Ordinal);
        var events = await new VaultSaveStore(_paths.DefaultVault).GuardEventsAsync(Ct);
        Assert.Equal(GuardVerdict.Suspicious, Assert.Single(events).Snapshot.Guard);
    }

    [Fact]
    public async Task Switching_off_after_exit_backups_in_the_settings_takes_effect_without_a_restart()
    {
        var engine = Engine();
        await engine.StartAsync(Ct);
        new SettingsFile(_paths.Settings).Save(new AppSettings { BackupAfterExit = false });
        File.SetLastWriteTimeUtc(_paths.Settings, DateTime.UtcNow.AddSeconds(5));

        await PlayAndClose(engine);

        Assert.Empty(await new VaultSaveStore(_paths.DefaultVault).ListAsync(Application.Saves.GameKey.Of(_game), Ct));
    }

    [Fact]
    public async Task A_restarted_watcher_keeps_the_earlier_activity()
    {
        var first = Engine();
        await first.StartAsync(Ct);
        await PlayAndClose(first);

        var second = Engine();
        await second.StartAsync(Ct);
        second.WriteStatus(_time.GetUtcNow());

        Assert.Contains(new WatcherStatusFile(_paths.WatcherStatus).Load()!.Activity, a => a.Kind == ActivityKind.BackedUp);
    }

    [Fact]
    public async Task A_backup_is_synced_to_the_cloud_and_a_failed_sync_is_retried_later()
    {
        new SettingsFile(_paths.Settings).Save(new AppSettings
        {
            Clouds = [new Cloud.CloudTarget(Cloud.CloudKind.Folder, "/mnt/nas/SaveVault", Guid.NewGuid())],
        });
        var engine = Engine();
        await engine.StartAsync(Ct);
        SyncFails = true;

        await PlayAndClose(engine);
        Assert.Single(_syncs);
        Assert.Equal(ActivityKind.SyncFailed, new WatcherStatusFile(_paths.WatcherStatus).Load()!.Activity[0].Kind);

        SyncFails = false;
        await Poll(engine, TimeSpan.FromMinutes(5));
        Assert.Single(_syncs); // not yet: retries wait 15 minutes
        await Poll(engine, TimeSpan.FromMinutes(11));
        Assert.Equal(2, _syncs.Count);
        engine.WriteStatus(_time.GetUtcNow());
        Assert.Equal(ActivityKind.Synced, new WatcherStatusFile(_paths.WatcherStatus).Load()!.Activity[0].Kind);

        await Poll(engine, TimeSpan.FromMinutes(30));
        Assert.Equal(2, _syncs.Count); // nothing new to sync
    }

    [Fact]
    public async Task A_backup_is_synced_to_every_cloud_place()
    {
        var id = Guid.NewGuid();
        new SettingsFile(_paths.Settings).Save(new AppSettings
        {
            Clouds =
            [
                new Cloud.CloudTarget(Cloud.CloudKind.Folder, "/mnt/nas/SaveVault", id),
                new Cloud.CloudTarget(Cloud.CloudKind.Rclone, "gdrive:SaveVault", id) { Destination = Guid.NewGuid() },
            ],
        });
        var engine = Engine();
        await engine.StartAsync(Ct);

        await PlayAndClose(engine);

        Assert.Equal(["/mnt/nas/SaveVault", "gdrive:SaveVault"], _syncs);
    }

    [Fact]
    public void Settings_written_by_one_dot_oh_keep_their_cloud_as_the_first_place()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.Settings)!);
        var id = Guid.NewGuid();
        File.WriteAllText(_paths.Settings,
            $$$"""{"Cloud":{"Kind":"Folder","Location":"/mnt/nas/SaveVault","VaultId":"{{{id}}}"}}""");

        var settings = new SettingsFile(_paths.Settings).Load();

        var place = Assert.Single(settings.Clouds);
        Assert.Equal(id, place.VaultId);
        Assert.Equal("/mnt/nas/SaveVault", settings.Cloud!.Location);
    }

    private async Task PlayAndClose(WatcherEngine engine)
    {
        _processes.Now = [new RunningProcess(10, "ember", Exe, null)];
        await Poll(engine, TimeSpan.FromSeconds(5));
        _processes.Now = [];
        await Poll(engine, TimeSpan.FromMinutes(10));
        await Poll(engine, TimeSpan.FromSeconds(25));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class ScriptedProcesses : IProcessList
    {
        public IReadOnlyList<RunningProcess> Now { get; set; } = [];

        public IReadOnlyList<RunningProcess> Current() => Now;
    }

    private sealed class RecordingNotifier : INotifier
    {
        public List<(string Title, string Body)> Sent { get; } = [];

        public void Notify(string title, string body) => Sent.Add((title, body));
    }

    private sealed class OneGame(DetectedGame game) : IGameScanner
    {
        public Task<ScanResult> RunAsync(ScanOptions options, CancellationToken cancellationToken) =>
            Task.FromResult(new ScanResult([game], [], 1, TimeSpan.Zero));
    }
}
