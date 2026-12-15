using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

using SaveVault.Desktop.Services;
using SaveVault.Desktop.ViewModels;
using SaveVault.Infrastructure.Settings;

namespace SaveVault.Desktop.Tests;

public sealed class WindowTests
{
    [AvaloniaFact]
    public async Task The_first_run_shows_what_was_found_and_opens_the_library_on_the_chosen_vault()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box, firstRun: true);

        Assert.True(model.IsFirstRun);
        Assert.False(model.IsConfigured);
        var firstRun = model.FirstRun!;
        await Ui.Until(() => firstRun.Launchers.Count > 0);
        Assert.Contains(firstRun.Launchers, l => l.Name == "Steam" && l.WithSaves == 1);
        Assert.Contains("5 games", firstRun.Found, StringComparison.Ordinal);

        firstRun.NextCommand.Execute(null);
        Assert.True(firstRun.IsVault);
        Assert.Equal(box.Paths.DefaultVault, firstRun.VaultFolder);
        firstRun.FinishCommand.Execute(null);

        Assert.True(model.IsLibrary);
        await Ui.Until(() => model.Library!.HasScanned);
        Assert.True(new SettingsFile(box.Paths.Settings).Load().FirstRunDone);
        Assert.Equal("5 games · 3 backed up", model.Library!.Summary);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_library_lists_the_games_and_opens_the_first_one_with_its_history()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        var library = model.Library!;
        await Ui.Until(() => library.HasScanned && library.Selected?.SnapshotCount > 0);

        Assert.Equal(["Hollow Lantern", "Moss and Marrow", "Neon Drift 2088", "Starfall Tactics", "Tidebreaker"],
            library.Games.Select(g => g.Title));
        var game = library.Selected!;
        Assert.Equal("Hollow Lantern", game.Title);
        Assert.Equal(6, game.SnapshotCount);
        Assert.True(game.Snapshots[0].IsLatest);
        Assert.Contains(game.Snapshots, s => s.IsSafety);
        Assert.True(game.Snapshots[^1].IsLast);
        Assert.Equal("Proton", game.Runtime);
        Assert.True(game.IsDeduplicated);
        Assert.True(game.SavedShare > 0.5, $"Saved only {game.SavedShare:P0}");

        var list = window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "GameList");
        Assert.Equal(5, list.ItemCount);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Arrow_keys_move_through_the_games_and_search_filters_them()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        var library = model.Library!;
        await Ui.Until(() => library.HasScanned && library.Selected is not null);

        var list = window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "GameList");
        list.ContainerFromIndex(0)!.Focus(NavigationMethod.Directional);
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        await Ui.Until(() => library.Selected?.Title == "Moss and Marrow");

        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        var search = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "SearchBox");
        Assert.True(search.IsFocused);
        window.KeyTextInput("drift");
        await Ui.Until(() => library.Games.Count == 1);
        Assert.Equal("Neon Drift 2088", library.Games[0].Title);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Ctrl_B_backs_up_the_selected_game()
    {
        using var box = new Sandbox();
        var game = box.AddGame("Paper Comet", "Steam", new Dictionary<string, int> { ["comet.sav"] = 50_000 });
        var (window, model) = Demo.Open(box);
        var library = model.Library!;
        await Ui.Until(() => library.HasScanned && library.Selected is not null);
        Assert.False(library.Selected!.IsBackedUp);

        window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control);
        await Ui.Until(() => library.Selected!.SnapshotCount == 1);

        Assert.True(library.Selected!.IsBackedUp);
        Assert.Contains("Backed up 1 file", library.Selected.Status, StringComparison.Ordinal);
        Assert.Equal(game.Title, library.Selected.Title);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_theme_switches_the_whole_palette()
    {
        using var box = new Sandbox();
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);

        model.ShowSettings();
        model.Settings.Theme = ThemeChoice.Light;
        Assert.Equal(ThemeVariant.Light, Avalonia.Application.Current!.ActualThemeVariant);
        Assert.Equal(Color.Parse("#F5F7F3"), ((ISolidColorBrush)window.Background!).Color);

        model.Settings.Theme = ThemeChoice.Dark;
        Assert.Equal(Color.Parse("#090C0A"), ((ISolidColorBrush)window.Background!).Color);
        Assert.Equal(ThemeChoice.Dark, new SettingsFile(box.Paths.Settings).Load().Theme);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_restore_asks_first_and_keeps_the_current_files_in_a_safety_snapshot()
    {
        using var box = new Sandbox();
        var lantern = await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        var library = model.Library!;
        await Ui.Until(() => library.Selected?.SnapshotCount == 6);
        var game = library.Selected!;
        var oldest = game.Snapshots[^1];

        box.Dialogs.Answer = false;
        await game.RestoreSnapshotCommand.ExecuteAsync(oldest);
        Assert.Single(box.Dialogs.Restores);
        Assert.Equal(6, game.SnapshotCount);

        // The player kept playing since the last backup: those files must survive the restore.
        Sandbox.Touch(lantern, "slot1.sav", 10, "unsaved progress");
        box.Dialogs.Answer = true;
        await game.RestoreSnapshotCommand.ExecuteAsync(oldest);
        await Ui.Until(() => game.SnapshotCount == 7);

        var preview = box.Dialogs.Restores[^1];
        Assert.Equal(oldest.Snapshot.Id, preview.Snapshot.Id);
        Assert.NotEmpty(preview.Changes);
        Assert.Contains("Restored", game.Status, StringComparison.Ordinal);
        Assert.True(game.Snapshots[0].IsSafety);
        Assert.Contains("previous files are kept", game.Status, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(lantern.Locations[0].Path, "slot1.sav")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_storage_page_adds_up_the_vault_and_checks_it()
    {
        using var box = new Sandbox();
        await Demo.FillAsync(box);
        var (window, model) = Demo.Open(box);
        await Ui.Until(() => model.Library!.HasScanned);

        await model.ShowStorageCommand.ExecuteAsync(null);
        var storage = model.Storage!;
        Assert.True(model.IsStorage);
        Assert.Equal(3, storage.Summary!.Games);
        Assert.True(storage.Summary.Footprint.Stored < storage.Summary.Footprint.Logical);

        await storage.CheckCommand.ExecuteAsync(true);
        Assert.False(storage.ResultIsProblem);
        Assert.StartsWith("Healthy", storage.Result, StringComparison.Ordinal);
        window.Close();
    }
}
