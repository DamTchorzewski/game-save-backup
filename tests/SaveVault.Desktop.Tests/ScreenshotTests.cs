using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;

using SaveVault.Desktop.Services;
using SaveVault.Infrastructure.Settings;

namespace SaveVault.Desktop.Tests;

/// <summary>
/// Renders the main views in both themes on a desktop (1440 × 900) and the library in the Deck layout (1280 × 800).
/// Every run proves they render; with
/// SAVEVAULT_SCREENSHOTS=1 the images are written to docs/images/screenshots for the README and pull requests.
/// </summary>
public sealed class ScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(ThemeChoice.Dark)]
    [InlineData(ThemeChoice.Light)]
    public async Task The_main_views_render_in_both_themes(ThemeChoice theme)
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        await box.Cloud.CreateAsync(Infrastructure.Cloud.CloudKind.Folder, Path.Combine(box.Root, "cloud"),
            "screenshot passphrase", CancellationToken.None);
        await box.Cloud.SyncAsync(null, CancellationToken.None);
        // Shown as the rclone remote most people use; the key stays the one just made.
        var settingsFile = new SettingsFile(box.Paths.Settings);
        settingsFile.Save(settingsFile.Load() with
        {
            Cloud = box.Cloud.Target! with { Kind = Infrastructure.Cloud.CloudKind.Rclone, Location = "gdrive:SaveVault" },
        });
        box.Watcher.IsRunning = true;
        box.Watcher.Status = new Infrastructure.Watcher.WatcherStatus
        {
            WatchedGames = 5,
            Activity =
            [
                new(Sandbox.Now.AddHours(-1), Infrastructure.Watcher.ActivityKind.Suspicious, "Moss and Marrow",
                    "Kept but flagged: world.sav is filled with zero bytes. Your last good snapshot is untouched."),
                new(Sandbox.Now.AddHours(-1.1), Infrastructure.Watcher.ActivityKind.Stopped, "Moss and Marrow", "Closed after 52 min."),
                new(Sandbox.Now.AddHours(-23), Infrastructure.Watcher.ActivityKind.BackedUp, "Hollow Lantern", "Backed up after the game closed."),
            ],
        };
        var (window, model) = Demo.Open(box);
        model.Settings.Theme = theme;
        window.Width = 1440;
        window.Height = 900;
        var library = model.Library!;
        await Ui.Until(() => library.Selected?.SnapshotCount == 6 && library.Selected.Changes.Count > 0);
        await Ui.Until(() => library.Games.Count(g => g.Avatar is not null) == 4 && library.Selected!.HasLogo);
        var name = theme.ToString().ToLowerInvariant();

        await Save(window, $"library-{name}");
        Assert.DoesNotContain("deck", window.Classes);
        window.Width = 1280;
        window.Height = 800;
        await Save(window, $"library-deck-{name}");
        Assert.Contains("deck", window.Classes);
        window.Width = 1440;
        window.Height = 900;
        await model.ShowStorageCommand.ExecuteAsync(null);
        await Save(window, $"storage-{name}");
        await model.ShowGuardCommand.ExecuteAsync(null);
        await Save(window, $"guard-{name}");
        model.ShowSettings();
        await Save(window, $"settings-{name}");
        window.Close();

        using var fresh = new Sandbox();
        await Demo.FillAsync(fresh);
        var (first, firstModel) = Demo.Open(fresh, firstRun: true);
        firstModel.Settings.Theme = theme;
        first.Width = 1440;
        first.Height = 900;
        await Ui.Until(() => firstModel.FirstRun!.Launchers.Count > 0);
        await Save(first, $"first-run-{name}");
        first.Close();
    }

    private static async Task Save(Avalonia.Controls.Window window, string name)
    {
        // Let the page cross-fade finish (160 ms) before the frame is taken.
        for (var i = 0; i < 30; i++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(16);
        }

        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Assert.Equal((int)window.Width, frame.PixelSize.Width);
        if (Environment.GetEnvironmentVariable("SAVEVAULT_SCREENSHOTS") == "1")
        {
            var folder = Path.Combine(Ui.RepositoryRoot(), "docs", "images", "screenshots");
            Directory.CreateDirectory(folder);
            frame.Save(Path.Combine(folder, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
    }
}
