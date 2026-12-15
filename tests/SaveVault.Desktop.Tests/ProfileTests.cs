using Avalonia.Headless.XUnit;

using SaveVault.Application.Saves;
using SaveVault.Domain.Games;

namespace SaveVault.Desktop.Tests;

public sealed class ProfileTests
{
    [AvaloniaFact]
    public async Task A_new_profile_shows_chips_filters_the_timeline_and_switches_back()
    {
        using var box = new Sandbox();
        var lantern = await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);
        model.Library!.Reveal(GameKey.Of(lantern));
        await Ui.Until(() => model.Library.Selected?.HasSnapshots == true);
        var game = model.Library.Selected!;
        Assert.False(game.HasManyProfiles);
        var before = File.ReadAllBytes(Path.Combine(lantern.Locations[0].Path, "slot1.sav"));

        box.Dialogs.Text = "Hardcore";
        await game.NewProfileCommand.ExecuteAsync(null);
        Assert.True(game.HasManyProfiles);
        Assert.Equal("Hardcore", game.ActiveProfile);
        Assert.Equal(["All", "Main", "Hardcore"], game.Profiles.Select(p => p.Label));
        Assert.True(game.Profiles[2].IsActive);
        Assert.True(game.Snapshots[0].ShowProfile);

        Sandbox.Touch(lantern, "slot1.sav", 1_000, "permadeath run");
        await game.BackupCommand.ExecuteAsync(null);
        await game.ShowProfileCommand.ExecuteAsync(game.Profiles.First(p => p.Name == GameProfile.Default));
        Assert.All(game.Snapshots, s => Assert.Equal(GameProfile.Default, s.Profile));
        Assert.True(game.CanSwitchToShown);
        Assert.Equal("Switch to Main", game.SwitchText);

        await game.SwitchProfileCommand.ExecuteAsync(null);
        Assert.Contains("Switch Hollow Lantern to Main?", box.Dialogs.Questions);
        Assert.Equal(GameProfile.Default, game.ActiveProfile);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(lantern.Locations[0].Path, "slot1.sav")));
        Assert.False(game.CanSwitchToShown);
        window.Close();
    }
}
