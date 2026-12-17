using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Application.Saves;
using SaveVault.Desktop.Services;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Cloud;
using SaveVault.Storage;

namespace SaveVault.Desktop.ViewModels;

/// <summary>
/// The sync matrix: every backed-up game against every place of the cloud copy, each cell saying whether all the
/// game's snapshots are there, from the places' last syncs (cloud.json). Sync one place or all of them.
/// </summary>
public sealed partial class SyncMatrixViewModel : ObservableObject
{
    private readonly LibraryViewModel _library;
    private readonly ISaveStore _store;
    private readonly ICloud? _cloud;
    private readonly TimeProvider _time;
    private Task? _loading;
    private bool _again;

    public SyncMatrixViewModel(LibraryViewModel library, ISaveStore store, ICloud? cloud, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(library);
        _library = library;
        _store = store;
        _cloud = cloud;
        _time = time;
        if (cloud is not null)
        {
            cloud.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                foreach (var game in library.AllGames)
                {
                    game.RefreshCloud();
                }

                _ = LoadAsync();
            });
        }
    }

    /// <summary>Opens a game's page by its key; set by the window.</summary>
    public Action<string>? OpenGame { get; set; }

    /// <summary>Sets up the cloud (the first place); set by the window to the settings' wizard.</summary>
    public Func<Task>? SetUp { get; set; }

    /// <summary>Adds a place; set by the window to the settings' wizard.</summary>
    public Func<Task>? AddPlace { get; set; }

    /// <summary>The columns: one per place.</summary>
    public ObservableCollection<MatrixPlace> Places { get; } = [];

    /// <summary>The rows: one per game with snapshots.</summary>
    public ObservableCollection<MatrixRow> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CloudOff))]
    public partial bool CloudOn { get; set; }

    public bool CloudOff => !CloudOn;

    [ObservableProperty]
    public partial bool IsSyncing { get; set; }

    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    /// <summary>The top bar's cloud pill: "Cloud: Synced (E2E Encrypted)".</summary>
    [ObservableProperty]
    public partial string Pill { get; set; } = "Cloud: Off";

    [ObservableProperty]
    public partial bool PillGood { get; set; }

    [ObservableProperty]
    public partial bool PillFailed { get; set; }

    [ObservableProperty]
    public partial string? Status { get; set; }

    [ObservableProperty]
    public partial bool StatusIsError { get; set; }

    /// <summary>Snapshots not yet in every place, all games together.</summary>
    [ObservableProperty]
    public partial int Waiting { get; set; }

    public bool HasRows => Rows.Count > 0;

    /// <summary>Reads every game's snapshots and every place's last sync.</summary>
    [RelayCommand]
    public Task LoadAsync()
    {
        // A change while loading (a sync that ends) loads once more afterwards, and every caller waits for that.
        if (_loading is { IsCompleted: false } running)
        {
            _again = true;
            return running;
        }

        _loading = LoadUntilFreshAsync();
        return _loading;
    }

    private async Task LoadUntilFreshAsync()
    {
        do
        {
            _again = false;
            await LoadOnceAsync();
        }
        while (_again);
    }

    private async Task LoadOnceAsync()
    {
        {
            var targets = _cloud?.Targets ?? [];
            CloudOn = targets.Count > 0;
            IsSyncing = _cloud?.IsSyncing ?? false;
            var games = _library.AllGames.Where(g => g.Latest is not null).OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ToList();
            var histories = new List<(GameViewModel Game, IReadOnlyList<GameSnapshot> Snapshots)>();
            foreach (var game in games)
            {
                histories.Add((game, await _store.ListAsync(game.Key, CancellationToken.None)));
            }

            var statuses = targets.Select(t => (Target: t, Status: _cloud!.StatusOf(t))).ToList();
            var now = _time.GetUtcNow();
            Places.Clear();
            foreach (var (target, status) in statuses)
            {
                var cells = histories.Select(h => new MatrixCell(h.Game.Title, SyncCellState.Of([.. h.Snapshots], status))).ToList();
                Places.Add(new MatrixPlace(target, status, now, cells, SyncPlaceCommand, IsSyncing));
            }

            Rows.Clear();
            foreach (var (game, snapshots) in histories)
            {
                var cells = statuses.Select(s => new MatrixCell(game.Title, SyncCellState.Of([.. snapshots], s.Status))).ToList();
                var row = new MatrixRow(game, cells, OpenCommand) { Snapshots = Format.Plural(snapshots.Count, "snapshot") };
                Rows.Add(row);
            }

            Waiting = Rows.Sum(r => r.Cells.Count == 0 ? 0 : r.Cells.Max(c => c.State.Missing));
            var failed = Places.Any(p => p.IsFailed);
            Summary = !CloudOn
                ? "Cloud sync is off. Set it up to keep an encrypted copy of every game in one or more places."
                : $"{Format.Plural(Rows.Count, "game")} × {Format.Plural(Places.Count, "place")} · "
                  + (Waiting == 0 ? "every snapshot is everywhere" : $"{Format.Plural(Waiting, "snapshot")} waiting");
            PillFailed = failed;
            PillGood = CloudOn && !failed && Waiting == 0;
            Pill = !CloudOn ? "Cloud: Off"
                : IsSyncing ? "Cloud: Syncing…"
                : failed ? "Cloud: Sync Failed"
                : Waiting > 0 ? $"Cloud: {Waiting} Waiting"
                : "Cloud: Synced (E2E Encrypted)";
            OnPropertyChanged(nameof(HasRows));
        }
    }

    [RelayCommand]
    public async Task SyncAllAsync()
    {
        if (_cloud is null || _cloud.Targets.Count == 0)
        {
            return;
        }

        await Run(async () =>
        {
            var result = await _cloud.SyncAsync(null, CancellationToken.None);
            return $"Synced with {Format.Plural(_cloud.Targets.Count, "place")}: {result.Uploaded} files up, {result.Downloaded} down.";
        });
    }

    [RelayCommand]
    public async Task SyncPlaceAsync(MatrixPlace? place)
    {
        if (_cloud is null || place is null)
        {
            return;
        }

        await Run(async () =>
        {
            var result = await _cloud.SyncAsync(place.Target, null, CancellationToken.None);
            return $"Synced with {place.Name}: {result.Uploaded} files up, {result.Downloaded} down.";
        });
    }

    [RelayCommand]
    public async Task SetUpCloudAsync()
    {
        if (SetUp is not null)
        {
            await SetUp();
            await LoadAsync();
        }
    }

    [RelayCommand]
    public async Task AddPlaceAsync()
    {
        if (AddPlace is not null)
        {
            await AddPlace();
            await LoadAsync();
        }
    }

    [RelayCommand]
    public void Open(MatrixRow? row)
    {
        if (row is not null)
        {
            OpenGame?.Invoke(row.Game.Key);
        }
    }

    private async Task Run(Func<Task<string>> action)
    {
        IsSyncing = true;
        try
        {
            Status = await action();
            StatusIsError = false;
        }
        catch (Exception ex) when (ex is VaultException or IOException or HttpRequestException or InvalidOperationException)
        {
            Status = ex.Message;
            StatusIsError = true;
        }
        finally
        {
            IsSyncing = false;
            await LoadAsync();
        }
    }
}

/// <summary>One cell: one game in one place.</summary>
public sealed record MatrixCell(string Game, SyncCellState State)
{
    public string Text => State.Text;

    public bool IsSynced => State.Cell == SyncCell.Synced;

    public bool IsFailed => State.Cell == SyncCell.Failed;

    public bool IsWaiting => State.Cell is SyncCell.Waiting or SyncCell.Never;
}

/// <summary>A column: a place, its last sync, and where every game is in it.</summary>
public sealed class MatrixPlace(CloudTarget target, CloudStatus? status, DateTimeOffset now,
    IReadOnlyList<MatrixCell> cells, System.Windows.Input.ICommand sync, bool syncing)
{
    public CloudTarget Target { get; } = target;

    public IReadOnlyList<MatrixCell> Cells { get; } = cells;

    public string Name => Places.Name(Target);

    public string Kind => Places.Kind(Target);

    /// <summary>A cloud drive through rclone, not a folder or a NAS share.</summary>
    public bool IsRemote => Target.Kind == CloudKind.Rclone;

    public bool IsFailed => status?.Error is not null;

    public bool IsSynced => !IsFailed && Cells.All(c => c.IsSynced || c.State.Cell == SyncCell.Empty) && status?.LastSuccess is not null;

    public string LastSync => status?.Error is { } error ? $"Failed: {error}"
        : status?.LastSuccess is { } last ? $"Synced {Format.Relative(last, now)}"
        : "Never synced";

    public string Counts => $"{Cells.Count(c => c.IsSynced)} of {Cells.Count} games complete";

    public System.Windows.Input.ICommand Sync { get; } = sync;

    public bool CanSync => !syncing;
}

/// <summary>A row: a game and its cells, one per place.</summary>
public sealed class MatrixRow(GameViewModel game, IReadOnlyList<MatrixCell> cells, System.Windows.Input.ICommand open)
{
    public GameViewModel Game { get; } = game;

    public IReadOnlyList<MatrixCell> Cells { get; } = cells;

    public System.Windows.Input.ICommand Open { get; } = open;

    /// <summary>"10 snapshots": every profile of the game.</summary>
    public string Snapshots { get; init; } = "";
}
