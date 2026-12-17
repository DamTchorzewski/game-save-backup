using SaveVault.Desktop.ViewModels;
using SaveVault.Desktop.Views;
using SaveVault.Domain.Games;

namespace SaveVault.Desktop.Tests;

/// <summary>Fictional games with a real history in a real vault: what the screenshots and the window tests show.</summary>
internal static class Demo
{
    public static async Task<DetectedGame> FillAsync(Sandbox box, bool withFork = false)
    {
        var lantern = box.AddGame("Hollow Lantern", "Steam",
            new Dictionary<string, int> { ["slot1.sav"] = 1_400_000, ["profile.dat"] = 24_000, ["settings.ini"] = 2_000 },
            prefix: "/home/deck/.steam/steam/steamapps/compatdata/400100/pfx");
        var starfall = box.AddGame("Starfall Tactics", "GOG Galaxy",
            new Dictionary<string, int> { ["campaign.sav"] = 600_000 });
        box.AddGame("Neon Drift 2088", "Epic Games", new Dictionary<string, int> { ["garage.bin"] = 90_000 });
        var moss = box.AddGame("Moss and Marrow", "Heroic", new Dictionary<string, int> { ["world.sav"] = 300_000 });
        box.AddGame("Tidebreaker", "Lutris", new Dictionary<string, int> { ["tide.sav"] = 40_000 });

        // Drawn art for four of them; Tidebreaker keeps the generated cover, as a game with no art anywhere does.
        box.Art.WithArt.UnionWith(["Hollow Lantern", "Starfall Tactics", "Neon Drift 2088", "Moss and Marrow"]);

        var store = box.OpenStore(box.Paths.DefaultVault);
        box.Time.SetUtcNow(Sandbox.Now.AddDays(-9));
        await store.BackupAsync(starfall, SnapshotReason.Manual, CancellationToken.None);
        var first = await store.BackupAsync(lantern, SnapshotReason.Manual, CancellationToken.None);

        string[] progress = ["Chapter 2: The Bell Tower", "Chapter 3: Sunken Archive", "Chapter 4: Ember Road"];
        TimeSpan[] gaps = [TimeSpan.FromDays(3), TimeSpan.FromDays(2.4), TimeSpan.FromDays(1.6)];
        for (var i = 0; i < progress.Length; i++)
        {
            box.Time.Advance(gaps[i]);
            Sandbox.Touch(lantern, "slot1.sav", 1_300_000 + (i * 7_000), progress[i]);
            Sandbox.Touch(lantern, "profile.dat", 100 + i, "x");
            await store.BackupAsync(lantern, i == 1 ? SnapshotReason.Automatic : SnapshotReason.Manual,
                CancellationToken.None);
        }

        // A restore of the first snapshot leaves a safety snapshot; then the player goes on from there.
        box.Time.Advance(TimeSpan.FromHours(20));
        Sandbox.Touch(lantern, "slot1.sav", 1_350_000, "A run that went wrong");
        await store.RestoreAsync(lantern, first.Snapshot.Id, CancellationToken.None);
        box.Time.Advance(TimeSpan.FromHours(5));
        Sandbox.Touch(lantern, "slot1.sav", 1_390_000, "Chapter 2 again, new route");
        await store.BackupAsync(lantern, SnapshotReason.Manual, CancellationToken.None);
        if (withFork)
        {
            await ForkAsync(box, store, lantern);
        }

        // A save the game wrote as zeros: kept, flagged by the Corruption Guard.
        box.Time.SetUtcNow(Sandbox.Now.AddHours(-3));
        await store.BackupAsync(moss, SnapshotReason.Automatic, CancellationToken.None);
        box.Time.Advance(TimeSpan.FromHours(2));
        File.WriteAllBytes(Path.Combine(moss.Locations[0].Path, "world.sav"), new byte[300_000]);
        await store.BackupAsync(moss, SnapshotReason.Automatic, CancellationToken.None);

        box.Time.SetUtcNow(Sandbox.Now);
        return lantern;
    }

    /// <summary>
    /// A second line of Hollow Lantern: forked from the Chapter 3 snapshot, switched to and played on, so the version
    /// tree has a fork with its own snapshots.
    /// </summary>
    private static async Task ForkAsync(Sandbox box, Infrastructure.Saves.VaultSaveStore store, DetectedGame lantern)
    {
        var key = Application.Saves.GameKey.Of(lantern);
        var history = await store.ListAsync(key, CancellationToken.None);
        var chapter3 = history.OrderBy(s => s.Time).ElementAt(2);
        box.Time.Advance(TimeSpan.FromHours(1));
        await store.ForkProfileAsync(key, chapter3.Id, "Hardcore run", CancellationToken.None);
        box.Time.Advance(TimeSpan.FromMinutes(10));
        await store.SwitchProfileAsync(lantern, "Hardcore run", CancellationToken.None);
        box.Time.Advance(TimeSpan.FromHours(8));
        Sandbox.Touch(lantern, "slot1.sav", 1_330_000, "Hardcore: the bell tower again");
        await store.BackupAsync(lantern, SnapshotReason.Automatic, CancellationToken.None);
        box.Time.Advance(TimeSpan.FromHours(6));
        Sandbox.Touch(lantern, "slot1.sav", 1_336_000, "Hardcore: sunken archive");
        await store.BackupAsync(lantern, SnapshotReason.Manual, CancellationToken.None);
    }

    /// <summary>
    /// Shows the cloud places under the names people use (an rclone remote, a NAS share), their sync records moved
    /// along; the keys and the files stay where the test made them.
    /// </summary>
    public static void ShowCloudAs(Sandbox box, params (Infrastructure.Cloud.CloudKind Kind, string Location)[] names)
    {
        var file = new Infrastructure.Settings.SettingsFile(box.Paths.Settings);
        var settings = file.Load();
        var book = Infrastructure.Cloud.CloudService.Read(box.Paths.CloudStatus);
        var renamed = settings.Clouds.Select((place, i) =>
        {
            if (i >= names.Length)
            {
                return place;
            }

            var shown = place with { Kind = names[i].Kind, Location = names[i].Location };
            if (book.Destinations.Remove(place.Key, out var status))
            {
                book.Destinations[shown.Key] = status;
            }

            return shown;
        }).ToList();
        file.Save(settings with { Clouds = renamed });
        File.WriteAllText(box.Paths.CloudStatus, System.Text.Json.JsonSerializer.Serialize(book));
    }

    /// <summary>The app as a returning user sees it, in a shown window.</summary>
    public static (MainWindow Window, MainWindowViewModel Model) Open(Sandbox box, bool firstRun = false)
    {
        if (!firstRun)
        {
            box.FinishFirstRun();
        }

        if (box.Time.GetUtcNow() < Sandbox.Now)
        {
            box.Time.SetUtcNow(Sandbox.Now);
        }

        var app = (App)Avalonia.Application.Current!;
        var model = app.Compose(box.Paths, new FakeScanner(box.Games), box.Dialogs, box.Time, box.OpenStore, box.Watcher, box.Cloud, box.Art);
        var window = new MainWindow { DataContext = model };
        window.Show();
        return (window, model);
    }
}
