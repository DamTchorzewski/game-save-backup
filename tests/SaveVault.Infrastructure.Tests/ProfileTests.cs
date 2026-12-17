using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Domain.Guard;
using SaveVault.Infrastructure.Saves;
using SaveVault.Storage;

namespace SaveVault.Infrastructure.Tests;

/// <summary>Profiles on a real vault: a save folder of three files that each profile changes its own way.</summary>
public sealed class ProfileTests : IDisposable
{
    private static readonly Dictionary<string, string> MainSave = new()
    {
        ["slot1.sav"] = "GVAS main campaign, chapter 3" + new string('m', 9000),
        ["slot2.sav"] = "GVAS main side quests" + new string('q', 9000),
        ["options.ini"] = "fov=90",
    };

    private static readonly Dictionary<string, string> ModdedSave = new()
    {
        ["slot1.sav"] = "GVAS modded run, chapter 1" + new string('x', 16000),
        ["mods.json"] = "[\"bigger-backpack\"]",
        ["options.ini"] = "fov=110",
    };

    private readonly string _root =
        PathText.Normalize(Path.Combine(Path.GetTempPath(), "savevault-tests", Guid.NewGuid().ToString("N")));

    public ProfileTests() => Live = MainSave;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Folder => PathText.Join(_root, "Saves");

    private string VaultPath => Path.Combine(_root, "vault");

    private DetectedGame Game => new("Starfall Tactics", null, [new SaveLocation(Folder, SaveKind.Save, IsDirectory: true)]);

    private string Key => GameKey.Of(Game);

    private VaultSaveStore Store(FaultInjector? faults = null) =>
        new(VaultPath, faults is null ? null : new VaultOptions { Faults = faults });

    private Dictionary<string, string> Live
    {
        get => Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(Folder, f).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal);
        set
        {
            if (Directory.Exists(Folder))
            {
                Directory.Delete(Folder, recursive: true);
            }

            Directory.CreateDirectory(Folder);
            foreach (var (name, text) in value)
            {
                File.WriteAllText(Path.Combine(Folder, name), text);
            }
        }
    }

    /// <summary>Main backed up; a Modded profile made from it, changed and backed up; Main active again.</summary>
    private async Task<VaultSaveStore> TwoProfiles()
    {
        var store = Store();
        await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        await store.CreateProfileAsync(Game, "Modded", Ct);
        Live = ModdedSave;
        await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        await store.SwitchProfileAsync(Game, GameProfile.Default, Ct);
        return store;
    }

    [Fact]
    public async Task A_new_profile_starts_from_the_live_save_and_takes_the_backups_after_it()
    {
        var store = Store();
        await store.BackupAsync(Game, SnapshotReason.Manual, Ct);

        var copy = await store.CreateProfileAsync(Game, "  Before the boss ", Ct);
        File.WriteAllText(Path.Combine(Folder, "slot1.sav"), "GVAS boss fight" + new string('b', 9000));
        var next = await store.BackupAsync(Game, SnapshotReason.Manual, Ct);

        Assert.Equal("Before the boss", copy.Profile);
        Assert.Equal("Before the boss", next.Snapshot.Profile);
        var profiles = await store.ProfilesAsync(Key, Ct);
        Assert.Equal(["Main", "Before the boss"], profiles.Select(p => p.Name));
        Assert.Equal([1, 2], profiles.Select(p => p.Snapshots));
        Assert.True(profiles[1].IsActive);
        await Assert.ThrowsAsync<VaultException>(() => store.CreateProfileAsync(Game, "before THE boss", Ct));
        await Assert.ThrowsAsync<VaultException>(() => store.CreateProfileAsync(Game, " ", Ct));
    }

    [Fact]
    public async Task Switching_swaps_the_live_save_and_keeps_what_was_there()
    {
        var store = await TwoProfiles();
        Assert.Equal(MainSave, Live);

        File.WriteAllText(Path.Combine(Folder, "slot2.sav"), "GVAS main side quests, one more" + new string('q', 9000));
        var toModded = await store.SwitchProfileAsync(Game, "Modded", Ct);

        Assert.Equal(ModdedSave, Live);
        Assert.Equal(GameProfile.Default, toModded.Kept!.Profile);
        Assert.Equal(SnapshotReason.Safety, toModded.Kept.Reason);
        Assert.Equal("Modded", (await store.ProfilesAsync(Key, Ct)).Single(p => p.IsActive).Name);

        await store.SwitchProfileAsync(Game, GameProfile.Default, Ct);
        Assert.StartsWith("GVAS main side quests, one more", Live["slot2.sav"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_profile_has_its_own_guard_baseline()
    {
        var store = Store();
        await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        await store.CreateProfileAsync(Game, "Speedrun", Ct);
        Live = new Dictionary<string, string> { ["slot1.sav"] = "GVAS any%" + new string('s', 1500) };
        var small = await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        Assert.Equal(GuardVerdict.Suspicious, small.Snapshot.Guard); // much smaller than the copy it started from
        await store.AcceptAsync(small.Snapshot.Id, Ct);

        await store.SwitchProfileAsync(Game, GameProfile.Default, Ct);
        await store.SwitchProfileAsync(Game, "Speedrun", Ct);
        File.AppendAllText(Path.Combine(Folder, "slot1.sav"), "split 2");
        var next = await store.BackupAsync(Game, SnapshotReason.Manual, Ct);

        // Compared with Speedrun's own last good snapshot, not with Main's large save backed up during the switch.
        Assert.Equal(GuardVerdict.Good, next.Snapshot.Guard);
    }

    [Fact]
    public async Task Restoring_a_snapshot_of_another_profile_makes_that_profile_active()
    {
        var store = await TwoProfiles();
        var modded = (await store.ListAsync(Key, Ct)).First(s => s.Profile == "Modded");

        await store.RestoreAsync(Game, modded.Id, Ct);
        File.AppendAllText(Path.Combine(Folder, "mods.json"), " ");
        var next = await store.BackupAsync(Game, SnapshotReason.Manual, Ct);

        Assert.Equal("Modded", next.Snapshot.Profile);
    }

    [Fact]
    public async Task Switching_to_a_profile_without_a_good_snapshot_is_refused_and_changes_nothing()
    {
        var store = await TwoProfiles();
        await Assert.ThrowsAsync<VaultException>(() => store.SwitchProfileAsync(Game, "Nope", Ct));
        Assert.Equal(MainSave, Live);
    }

    /// <summary>
    /// The crash-in-the-middle fixture: a switch from Main to Modded is cut at every write point it passes. Opened
    /// again, the live save is wholly one profile's, the active profile says which, and both saves are still there.
    /// </summary>
    [Fact]
    public async Task A_switch_cut_anywhere_leaves_one_whole_profile_live_and_loses_nothing()
    {
        var points = new List<string>();
        await TwoProfiles();
        await Store(new FaultInjector { OnPoint = points.Add }).SwitchProfileAsync(Game, "Modded", Ct);
        Assert.Contains("switch:intent-written", points);
        Assert.Contains("switch:restored", points);
        Assert.Contains(points, p => p.StartsWith("restore:swap:", StringComparison.Ordinal));

        foreach (var point in points.Distinct())
        {
            Directory.Delete(_root, recursive: true);
            Live = MainSave;
            await TwoProfiles();
            var crashing = Store(new FaultInjector
            {
                OnPoint = p =>
                {
                    if (p == point)
                    {
                        throw new SimulatedCrashException(p);
                    }
                },
            });

            await Assert.ThrowsAnyAsync<Exception>(() => crashing.SwitchProfileAsync(Game, "Modded", Ct));

            var store = Store();
            var active = (await store.ProfilesAsync(Key, Ct)).Single(p => p.IsActive).Name;
            var live = Live;
            Assert.True(live.SequenceEqual(active == "Modded" ? ModdedSave : MainSave, null) || Same(live, active),
                $"after a crash at {point} the live save is not wholly {active}");
            Assert.False(File.Exists(Path.Combine(VaultPath, "profiles", "switch.json")), point);

            // Finishing the switch now works, and both saves come back.
            await store.SwitchProfileAsync(Game, "Modded", Ct);
            Assert.Equal(ModdedSave, Live);
            await store.SwitchProfileAsync(Game, GameProfile.Default, Ct);
            Assert.Equal(MainSave, Live);
        }

        bool Same(Dictionary<string, string> live, string profile) =>
            (profile == "Modded" ? ModdedSave : MainSave).All(p => live.GetValueOrDefault(p.Key) == p.Value)
            && live.Count == (profile == "Modded" ? ModdedSave : MainSave).Count;
    }

    [Fact]
    public async Task Forking_an_older_snapshot_starts_a_profile_from_it_and_leaves_the_live_save_alone()
    {
        var store = Store();
        var old = await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        File.WriteAllText(Path.Combine(Folder, "slot1.sav"), "GVAS main campaign, chapter 4" + new string('n', 9000));
        await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        var live = Live;

        var fork = await store.ForkProfileAsync(Key, old.Snapshot.Id, " Hardcore run ", Ct);

        Assert.Equal("Hardcore run", fork.Profile);
        Assert.Equal(old.Snapshot.Id, fork.ForkOf);
        Assert.Equal(GameProfile.Default, fork.ForkProfile);
        Assert.Equal(live, Live);
        var profiles = await store.ProfilesAsync(Key, Ct);
        Assert.True(profiles.Single(p => p.Name == GameProfile.Default).IsActive);
        var listed = (await store.ListAsync(Key, Ct)).Single(s => s.Id == fork.Id);
        Assert.Equal(old.Snapshot.Id, listed.ForkOf);
        await store.SwitchProfileAsync(Game, "Hardcore run", Ct);
        Assert.Equal(MainSave, Live);
        await Assert.ThrowsAsync<VaultException>(() => store.ForkProfileAsync(Key, old.Snapshot.Id, "hardcore RUN", Ct));
    }

    [Fact]
    public async Task Renaming_the_profile_a_fork_came_from_keeps_the_fork_linked()
    {
        var store = Store();
        var old = await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        await store.ForkProfileAsync(Key, old.Snapshot.Id, "Hardcore run", Ct);
        var made = await store.CreateProfileAsync(Game, "Modded", Ct);
        Assert.Equal(old.Snapshot.Id, made.ForkOf);

        await store.RenameProfileAsync(Key, GameProfile.Default, "Story", Ct);

        var snapshots = await store.ListAsync(Key, Ct);
        var forks = snapshots.Where(s => s.ForkOf is not null).ToList();
        Assert.Equal(2, forks.Count);
        Assert.All(forks, f => Assert.Equal("Story", f.ForkProfile));
        Assert.All(forks, f => Assert.Contains(snapshots, s => s.Id == f.ForkOf && s.Profile == "Story"));
    }

    [Fact]
    public async Task Renaming_a_profile_relabels_its_snapshots_and_keeps_it_active_and_switchable()
    {
        var store = Store();
        await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        await store.CreateProfileAsync(Game, "Modded", Ct);
        Live = ModdedSave;
        await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        var before = await store.ListAsync(Key, Ct);

        await store.RenameProfileAsync(Key, "Modded", "Ironman", Ct);

        var profiles = await store.ProfilesAsync(Key, Ct);
        Assert.Equal(["Main", "Ironman"], profiles.Select(p => p.Name));
        Assert.True(profiles.Single(p => p.Name == "Ironman").IsActive);
        var after = await store.ListAsync(Key, Ct);
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(before.Select(s => s.Time), after.Select(s => s.Time));
        Assert.All(after.Where(s => s.Profile != "Main"), s => Assert.Equal("Ironman", s.Profile));
        await store.SwitchProfileAsync(Game, "Main", Ct);
        Assert.Equal(MainSave, Live);
        await store.SwitchProfileAsync(Game, "Ironman", Ct);
        Assert.Equal(ModdedSave, Live);
        await Assert.ThrowsAsync<VaultException>(() => store.RenameProfileAsync(Key, "Ironman", "main", Ct));
    }

    [Fact]
    public async Task Deleting_a_profile_forgets_its_snapshots_but_never_the_active_one()
    {
        var store = Store();
        await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        await store.CreateProfileAsync(Game, "Modded", Ct);
        await Assert.ThrowsAsync<VaultException>(() => store.DeleteProfileAsync(Key, "Modded", Ct));
        await store.SwitchProfileAsync(Game, "Main", Ct);

        var forgotten = await store.DeleteProfileAsync(Key, "Modded", Ct);

        Assert.Equal(1, forgotten);
        Assert.Equal(["Main"], (await store.ProfilesAsync(Key, Ct)).Select(p => p.Name));
        Assert.All(await store.ListAsync(Key, Ct), s => Assert.Equal("Main", s.Profile));
    }

    [Fact]
    public async Task Retention_keeps_the_newest_snapshots_of_its_own_profile_only()
    {
        var store = Store();
        for (var i = 0; i < 5; i++)
        {
            Live = new Dictionary<string, string>(MainSave) { ["options.ini"] = "fov=" + i };
            await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        }

        await store.CreateProfileAsync(Game, "Modded", Ct);
        await store.SwitchProfileAsync(Game, "Main", Ct);
        Assert.Equal(RetentionPolicy.KeepAll, await store.RetentionAsync(Key, "Main", Ct));

        var forgotten = await store.SetRetentionAsync(Key, "Main", new RetentionPolicy(KeepLast: 3), Ct);

        Assert.True(forgotten >= 2);
        var history = await store.ListAsync(Key, Ct);
        Assert.Equal(3, history.Count(s => s.Profile == "Main"));
        Assert.Contains(history, s => s.Profile == "Modded");
        Assert.Equal(new RetentionPolicy(3), await store.RetentionAsync(Key, "Main", Ct));

        // Applied after each backup too.
        Live = new Dictionary<string, string>(MainSave) { ["options.ini"] = "fov=new" };
        await store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        Assert.Equal(3, (await store.ListAsync(Key, Ct)).Count(s => s.Profile == "Main"));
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
}
