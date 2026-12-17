using Avalonia.Headless.XUnit;

using SaveVault.Desktop.Services;
using SaveVault.Desktop.ViewModels;
using SaveVault.Infrastructure.Settings;

namespace SaveVault.Desktop.Tests;

/// <summary>Several places for the cloud copy, the sync matrix and the phone layout.</summary>
public sealed class CloudPlacesTests
{
    private const string Passphrase = "moss marrow lantern";

    [AvaloniaFact]
    public async Task A_second_place_is_added_synced_shown_in_the_matrix_and_removed()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        var first = Path.Combine(box.Root, "nas", "SaveVault");
        var second = Path.Combine(box.Root, "usb", "SaveVault");
        await box.Cloud.CreateAsync(Infrastructure.Cloud.CloudKind.Folder, first, Passphrase, CancellationToken.None);
        await box.Cloud.SyncAsync(null, CancellationToken.None);
        box.Dialogs.CloudSetup = async setup =>
        {
            Assert.True(setup.AddingPlace);
            setup.Folder = second;
            await setup.NextCommand.ExecuteAsync(null);
            Assert.Equal(CloudStep.Done, setup.Step);
            Assert.Contains("in sync", setup.Summary, StringComparison.Ordinal);
            setup.CloseCommand.Execute(null);
        };
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);
        var settings = model.Settings;
        settings.RefreshCloud();
        Assert.True(settings.AddPlaceCommand.CanExecute(null));

        await settings.AddPlaceCommand.ExecuteAsync(null);

        Assert.Equal(2, settings.CloudPlaces.Count);
        Assert.Equal(2, new SettingsFile(box.Paths.Settings).Load().Clouds.Count);
        Assert.True(File.Exists(Path.Combine(second, "keys.json")));
        Assert.Contains("2 places", settings.CloudText, StringComparison.Ordinal);

        await model.ShowMatrixAsync();
        var matrix = model.Matrix!;
        Assert.True(model.IsMatrix);
        Assert.Equal(2, matrix.Places.Count);
        Assert.Equal(3, matrix.Rows.Count);
        Assert.All(matrix.Rows, r => Assert.All(r.Cells, c => Assert.Equal(SyncCell.Synced, c.State.Cell)));
        Assert.Equal(0, matrix.Waiting);
        Assert.True(matrix.PillGood);

        box.Dialogs.Answer = true;
        await settings.RemovePlaceCommand.ExecuteAsync(settings.CloudPlaces[1]);

        Assert.Single(settings.CloudPlaces);
        Assert.Contains("Stop syncing with", box.Dialogs.Questions[^1], StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(second, "keys.json")));
        await matrix.LoadAsync();
        Assert.Single(matrix.Places);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_narrow_window_shows_the_phone_tabs_and_the_bumpers_move_between_them()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box, withFork: true);
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);
        Assert.False(model.IsPhone);
        Assert.True(model.HasTitleBar);
        Assert.True(window.ExtendClientAreaToDecorationsHint);

        // The phone layout has no top bar, so the window keeps the system's title bar.
        window.Width = 390;
        await Ui.Until(() => model.IsPhone);
        Assert.True(model.IsLibraryTab);
        Assert.False(model.HasTitleBar);
        Assert.False(window.ExtendClientAreaToDecorationsHint);

        await model.ShowTabCommand.ExecuteAsync(PhoneTab.Cloud);
        Assert.True(model.IsCloudTab);
        Assert.Contains("Cloud Off", model.PhonePill, StringComparison.Ordinal);
        model.CyclePage(1);
        await Ui.Until(() => model.IsSettingsTab);
        model.CyclePage(1);
        await Ui.Until(() => model.IsLibraryTab);

        // Opening a game from the library goes to its timeline, with the fork drawn as a second lane.
        model.Library!.OpenCommand.Execute(model.Library.Games.First(g => g.Title == "Hollow Lantern"));
        await Ui.Until(() => model.IsTimelineTab);
        await Ui.Until(() => model.Tree!.Game?.Lanes == 2);

        window.Width = 1440;
        await Ui.Until(() => !model.IsPhone);
        Assert.True(window.ExtendClientAreaToDecorationsHint);
        window.Close();
    }
}
