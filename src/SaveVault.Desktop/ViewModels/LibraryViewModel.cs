using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Desktop.Services;
using SaveVault.Domain.Games;
using SaveVault.Storage;

namespace SaveVault.Desktop.ViewModels;

/// <summary>Which games the library shows.</summary>
public enum LibraryFilter
{
    All,
    Installed,
    BackedUp,
}

/// <summary>The library: every game with saves, a search box and the selected game's page.</summary>
public sealed partial class LibraryViewModel(IGameScanner scanner, ISaveStore store, IDialogs dialogs, TimeProvider time)
    : ObservableObject
{
    private List<GameViewModel> _all = [];

    public ObservableCollection<GameViewModel> Games { get; } = [];

    public IReadOnlyList<LibraryFilter> Filters { get; } = Enum.GetValues<LibraryFilter>();

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial LibraryFilter Filter { get; set; } = LibraryFilter.All;

    [ObservableProperty]
    public partial GameViewModel? Selected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(BackupAllCommand))]
    public partial bool IsScanning { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool HasScanned { get; set; }

    public bool IsEmpty => HasScanned && Games.Count == 0;

    /// <summary>The status pill of the top bar: "12 games · 9 backed up".</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "Looking for games";

    public int Count => _all.Count;

    /// <summary>Every game found, whatever the search and filter.</summary>
    public IReadOnlyList<GameViewModel> AllGames => _all;

    /// <summary>Backed-up games whose newest snapshot the guard trusts, for the status pills.</summary>
    public int Guarded => _all.Count(g => g.Latest is { IsTrusted: true });

    /// <summary>A game was opened from its card (the phone layout goes to its timeline).</summary>
    public event Action<GameViewModel>? Opened;

    [RelayCommand]
    public void Open(GameViewModel? game)
    {
        if (game is null)
        {
            return;
        }

        Selected = game;
        Opened?.Invoke(game);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    public async Task ScanAsync()
    {
        IsScanning = true;
        Status = "Looking for games…";
        try
        {
            var result = await scanner.RunAsync(new ScanOptions(), CancellationToken.None);
            var latest = await store.LatestAsync(CancellationToken.None);
            var selectedKey = Selected?.Key;
            _all =
            [
                .. result.Games
                    .Where(g => g.HasSaves || g.Installation is not null)
                    .Select(g => new GameViewModel(g, latest.GetValueOrDefault(GameKey.Of(g)), store, dialogs, time)
                    {
                        Cloud = Cloud,
                        Art = Art,
                    }),
            ];
            _ = LoadArtAsync(_all);
            HasScanned = true;
            Apply();
            UpdateSummary();
            Selected = Games.FirstOrDefault(g => g.Key == selectedKey) ?? Games.FirstOrDefault();
            var withSaves = _all.Count(g => g.HasSaves);
            Status = $"{Format.Plural(_all.Count, "game")}, {withSaves} with saves"
                     + (result.ManifestGames == 0 ? " · save locations not downloaded yet (offline?)" : "")
                     + (result.Problems.Count > 0 ? " · " + string.Join("; ", result.Problems) : "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or VaultException)
        {
            Status = "The scan failed: " + ex.Message;
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>Backs up every game with saves; a game that fails does not stop the others.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    public async Task BackupAllAsync()
    {
        IsScanning = true;
        var changed = 0;
        var failed = new List<string>();
        try
        {
            foreach (var game in _all.Where(g => g.HasSaves))
            {
                Status = $"Backing up {game.Title}…";
                try
                {
                    var result = await store.BackupAsync(game.Game, SnapshotReason.Manual, CancellationToken.None);
                    game.Latest = result.Snapshot;
                    changed += result.Unchanged ? 0 : 1;
                }
                catch (Exception ex) when (ex is VaultException or IOException or UnauthorizedAccessException)
                {
                    failed.Add(game.Title);
                }
            }

            UpdateSummary();
            Status = $"Backed up {Format.Plural(changed, "game")} with changes"
                     + (failed.Count > 0 ? $"; failed: {string.Join(", ", failed)}" : "") + ".";
            if (Selected is not null)
            {
                await Selected.LoadHistoryAsync();
            }
        }
        finally
        {
            IsScanning = false;
        }
    }

    private bool IsIdle() => !IsScanning;

    /// <summary>The cloud copy, for the game page's cloud card; null when the app runs without one (tests).</summary>
    public ICloud? Cloud { get; set; }

    public IGameArt? Art { get; set; }

    /// <summary>The art of every game, a few at a time, the selected one first; the list shows as soon as it is scanned.</summary>
    private async Task LoadArtAsync(IReadOnlyList<GameViewModel> games)
    {
        if (Art is null)
        {
            return;
        }

        var ordered = games.OrderBy(g => g == Selected ? 0 : 1).ToList();
        using var gate = new SemaphoreSlim(3);
        await Task.WhenAll(ordered.Select(async game =>
        {
            await gate.WaitAsync();
            try
            {
                await game.LoadArtAsync();
            }
            finally
            {
                gate.Release();
            }
        }));
    }

    /// <summary>Backups made elsewhere (the watcher): new latest snapshots, and the open game's history.</summary>
    public async Task RefreshBackupsAsync()
    {
        var latest = await store.LatestAsync(CancellationToken.None);
        foreach (var game in _all)
        {
            game.Latest = latest.GetValueOrDefault(game.Key);
        }

        UpdateSummary();
        if (Selected is not null)
        {
            await Selected.LoadHistoryAsync();
        }
    }

    /// <summary>Shows a game by its key, clearing search and filter if they hide it.</summary>
    public void Reveal(string key)
    {
        var game = _all.FirstOrDefault(g => g.Key == key);
        if (game is null)
        {
            return;
        }

        if (!Games.Contains(game))
        {
            Search = "";
            Filter = LibraryFilter.All;
        }

        Selected = game;
    }

    private void UpdateSummary()
    {
        Summary = $"{Format.Plural(_all.Count(g => g.HasSaves), "game")} · {_all.Count(g => g.Latest is not null)} backed up";
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(Guarded));
        OnPropertyChanged(nameof(Monitored));
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(AllGames));
    }

    partial void OnSearchChanged(string value) => Apply();

    partial void OnFilterChanged(LibraryFilter value)
    {
        OnPropertyChanged(nameof(IsAllFilter));
        OnPropertyChanged(nameof(IsInstalledFilter));
        OnPropertyChanged(nameof(IsBackedUpFilter));
        Apply();
    }

    public bool IsAllFilter => Filter == LibraryFilter.All;

    public bool IsInstalledFilter => Filter == LibraryFilter.Installed;

    public bool IsBackedUpFilter => Filter == LibraryFilter.BackedUp;

    [RelayCommand]
    public void ShowFilter(LibraryFilter filter) => Filter = filter;

    /// <summary>The top bar's pill: "5 Games Monitored • 60% Guarded".</summary>
    public string Monitored
    {
        get
        {
            var withSaves = _all.Count(g => g.HasSaves);
            return withSaves == 0
                ? "No games monitored yet"
                : $"{withSaves} Games Monitored • {Format.Percent((double)Guarded / withSaves)} Guarded";
        }
    }

    partial void OnSelectedChanged(GameViewModel? oldValue, GameViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsCurrent = false;
        }

        if (newValue is not null)
        {
            newValue.IsCurrent = true;
        }
    }

    partial void OnSelectedChanged(GameViewModel? value)
    {
        if (value is not null)
        {
            _ = value.LoadHistoryAsync();
        }
    }

    private void Apply()
    {
        var selected = Selected;
        Games.Clear();
        foreach (var game in _all
                     .Where(g => Search.Length == 0 || g.Title.Contains(Search, StringComparison.OrdinalIgnoreCase))
                     .Where(g => Filter switch
                     {
                         LibraryFilter.Installed => g.Game.Installation is not null,
                         LibraryFilter.BackedUp => g.Latest is not null,
                         _ => true,
                     })
                     .OrderByDescending(g => g.HasSaves)
                     .ThenBy(g => g.Title, StringComparer.OrdinalIgnoreCase))
        {
            Games.Add(game);
        }

        if (selected is not null && Games.Contains(selected))
        {
            Selected = selected;
        }

        OnPropertyChanged(nameof(IsEmpty));
    }
}
