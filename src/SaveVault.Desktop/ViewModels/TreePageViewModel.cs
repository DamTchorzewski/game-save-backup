using CommunityToolkit.Mvvm.ComponentModel;

namespace SaveVault.Desktop.ViewModels;

/// <summary>
/// The version tree page: one game's whole history drawn as a tree, with its forks, taller than on the game page.
/// The game is the library's selected one, so both pages always show the same game.
/// </summary>
public sealed partial class TreePageViewModel : ObservableObject
{
    public TreePageViewModel(LibraryViewModel library)
    {
        ArgumentNullException.ThrowIfNull(library);
        Library = library;
        library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LibraryViewModel.Selected))
            {
                OnPropertyChanged(nameof(Game));
            }
        };
    }

    public LibraryViewModel Library { get; }

    /// <summary>The game shown; choosing another one here selects it in the library too.</summary>
    public GameViewModel? Game
    {
        get => Library.Selected;
        set
        {
            if (value is not null)
            {
                Library.Selected = value;
            }
        }
    }

    /// <summary>The games that have a history to draw.</summary>
    public IReadOnlyList<GameViewModel> Games => [.. Library.AllGames.Where(g => g.IsBackedUp).OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase)];

    /// <summary>Called when the page is shown: the game list may have changed since.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(Games));
        OnPropertyChanged(nameof(Game));
    }
}
