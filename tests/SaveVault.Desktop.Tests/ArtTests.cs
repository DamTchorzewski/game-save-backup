using Avalonia.Headless.XUnit;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;

namespace SaveVault.Desktop.Tests;

public sealed class ArtTests
{
    [AvaloniaFact]
    public async Task The_library_shows_each_games_art_and_a_generated_cover_without_any()
    {
        using var box = new Sandbox();
        var lantern = await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);
        var library = model.Library!;

        await Ui.Until(() => library.Games.Single(g => g.Title == "Hollow Lantern").Avatar is not null);
        var game = library.Games.Single(g => g.Title == "Hollow Lantern");
        Assert.NotNull(game.HeroImage);
        Assert.True(game.HasLogo);
        Assert.Null(library.Games.Single(g => g.Title == "Tidebreaker").Avatar);
        Assert.Equal(GameKey.Of(lantern), game.Key);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Change_art_offers_choices_and_uses_the_one_picked()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);
        var tide = model.Library!.Games.Single(g => g.Title == "Tidebreaker");
        Assert.Null(tide.Cover);

        box.Dialogs.OnArtPicker = async picker =>
        {
            Assert.Equal(3, picker.Options.Count);
            Assert.All(picker.Options, o => Assert.NotNull(o.Preview));
            await picker.UseCommand.ExecuteAsync(picker.Options[1]);
        };
        await tide.ChangeArtCommand.ExecuteAsync(null);

        Assert.NotNull(tide.Cover);
        Assert.Equal(ArtKind.Cover, box.Dialogs.ArtPickers.Single().Kind);
        window.Close();
    }
}
