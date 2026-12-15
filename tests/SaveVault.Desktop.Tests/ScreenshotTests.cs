using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;

using SaveVault.Desktop.Services;

namespace SaveVault.Desktop.Tests;

/// <summary>
/// Renders the main views in both themes at the Steam Deck's 1280 × 800. Every run proves they render; with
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
        var (window, model) = Demo.Open(box);
        model.Settings.Theme = theme;
        window.Width = 1280;
        window.Height = 800;
        var library = model.Library!;
        await Ui.Until(() => library.Selected?.SnapshotCount == 6 && library.Selected.Changes.Count > 0);
        var name = theme.ToString().ToLowerInvariant();

        await Save(window, $"library-{name}");
        await model.ShowStorageCommand.ExecuteAsync(null);
        await Save(window, $"storage-{name}");
        model.ShowSettings();
        await Save(window, $"settings-{name}");
        window.Close();

        using var fresh = new Sandbox();
        await Demo.FillAsync(fresh);
        var (first, firstModel) = Demo.Open(fresh, firstRun: true);
        firstModel.Settings.Theme = theme;
        first.Width = 1280;
        first.Height = 800;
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
        Assert.Equal(1280, frame.PixelSize.Width);
        if (Environment.GetEnvironmentVariable("SAVEVAULT_SCREENSHOTS") == "1")
        {
            var folder = Path.Combine(Ui.RepositoryRoot(), "docs", "images", "screenshots");
            Directory.CreateDirectory(folder);
            frame.Save(Path.Combine(folder, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
    }
}
