using System.Reflection;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Desktop.Services;
using SaveVault.Infrastructure.Watcher;

namespace SaveVault.Desktop.ViewModels;

/// <summary>The pages of a configured app; built once the vault location is known.</summary>
public sealed record AppPages(LibraryViewModel Library, StorageViewModel Storage, GuardViewModel Guard);

/// <summary>
/// The window: the first-run guide until it is finished, then the rail with Library, Storage and Settings, the status
/// pills and the global search of the top bar.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly Func<string, AppPages> _createPages;
    private readonly IWatcherControl? _watcher;
    private bool _started;
    private DateTimeOffset _seenActivity = DateTimeOffset.MaxValue;

    public MainWindowViewModel(SettingsViewModel settings, Func<string, AppPages> createPages,
        Func<Action<string>, FirstRunViewModel>? firstRun, string vaultFolder, IWatcherControl? watcher = null)
    {
        ArgumentNullException.ThrowIfNull(createPages);
        Settings = settings;
        _createPages = createPages;
        _watcher = watcher;
        if (firstRun is null)
        {
            Open(vaultFolder);
        }
        else
        {
            FirstRun = firstRun(Open);
            CurrentPage = FirstRun;
        }
    }

    public SettingsViewModel Settings { get; }

    public FirstRunViewModel? FirstRun { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfigured))]
    public partial LibraryViewModel? Library { get; set; }

    [ObservableProperty]
    public partial StorageViewModel? Storage { get; set; }

    [ObservableProperty]
    public partial GuardViewModel? Guard { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatcherPill))]
    public partial bool WatcherOn { get; set; }

    public string WatcherPill => WatcherOn ? "Watcher on" : "Watcher off";

    /// <summary>A flagged save the watcher found: the window shows it as a notification.</summary>
    public event Action<string, string>? Alert;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibrary), nameof(IsStorage), nameof(IsSettings), nameof(IsFirstRun),
        nameof(IsGuard))]
    public partial ObservableObject? CurrentPage { get; set; }

    /// <summary>The view moves the keyboard focus to the search box (Ctrl+F).</summary>
    public event Action? SearchRequested;

    public bool IsConfigured => Library is not null;

    public bool IsFirstRun => CurrentPage is FirstRunViewModel;

    public bool IsLibrary => CurrentPage is LibraryViewModel;

    public bool IsStorage => CurrentPage is StorageViewModel;

    public bool IsGuard => CurrentPage is GuardViewModel;

    public bool IsSettings => CurrentPage is SettingsViewModel;

    public string Version { get; } = "v" + (typeof(MainWindowViewModel).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0");

    /// <summary>Called once the window is shown: looks for games, or for launchers on the first run.</summary>
    public async Task StartAsync()
    {
        _started = true;
        if (FirstRun is not null)
        {
            await FirstRun.DetectAsync();
        }
        else if (Library is { HasScanned: false })
        {
            await Library.ScanCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand]
    public void FocusSearch()
    {
        ShowLibrary();
        SearchRequested?.Invoke();
    }

    /// <summary>The page before (-1) or after (1) the current one on the rail, wrapping around; for LB and RB.</summary>
    public void CyclePage(int step)
    {
        if (IsFirstRun)
        {
            return;
        }

        var index = IsLibrary ? 0 : IsStorage ? 1 : IsGuard ? 2 : IsSettings ? 3 : 0;
        switch (((index + step) % 4 + 4) % 4)
        {
            case 0:
                ShowLibrary();
                break;
            case 1:
                _ = ShowStorageAsync();
                break;
            case 2:
                _ = ShowGuardAsync();
                break;
            default:
                ShowSettings();
                break;
        }
    }

    [RelayCommand]
    public void ShowLibrary()
    {
        if (Library is not null)
        {
            CurrentPage = Library;
        }
    }

    [RelayCommand]
    public async Task ShowStorageAsync()
    {
        if (Storage is not null)
        {
            CurrentPage = Storage;
            await Storage.LoadAsync();
        }
    }

    [RelayCommand]
    public async Task ShowGuardAsync()
    {
        if (Guard is not null)
        {
            CurrentPage = Guard;
            await Guard.LoadAsync();
        }
    }

    /// <summary>
    /// Every few seconds: is the watcher running, and did it back up or flag something since the last look.
    /// </summary>
    public async Task TickAsync()
    {
        if (_watcher is null)
        {
            return;
        }

        _watcher.Refresh();
        WatcherOn = _watcher.IsRunning;
        var activity = _watcher.Status?.Activity ?? [];
        var fresh = activity.Where(a => a.Time > _seenActivity).ToList();
        _seenActivity = activity.Count > 0 ? activity[0].Time : _seenActivity == DateTimeOffset.MaxValue
            ? DateTimeOffset.MinValue
            : _seenActivity;
        if (fresh.Count == 0)
        {
            return;
        }

        foreach (var flagged in fresh.Where(a => a.Kind == ActivityKind.Suspicious))
        {
            Alert?.Invoke($"{flagged.Title}: the save looks damaged", flagged.Message);
        }

        if (fresh.Any(a => a.Kind is ActivityKind.BackedUp or ActivityKind.Suspicious) && Library is not null)
        {
            await Library.RefreshBackupsAsync();
            if (IsGuard)
            {
                await Guard!.LoadAsync();
            }
        }
    }

    [RelayCommand]
    public void ShowSettings()
    {
        if (IsConfigured)
        {
            Settings.RefreshWatcher();
            CurrentPage = Settings;
        }
    }

    /// <summary>Builds the pages for the chosen vault and shows the library.</summary>
    private void Open(string vaultFolder)
    {
        var pages = _createPages(vaultFolder);
        Library = pages.Library;
        Storage = pages.Storage;
        Guard = pages.Guard;
        Guard.OpenGame = key =>
        {
            ShowLibrary();
            Library.Reveal(key);
        };
        FirstRun = null;
        OnPropertyChanged(nameof(FirstRun));
        CurrentPage = Library;
        if (_started)
        {
            _ = Library.ScanCommand.ExecuteAsync(null);
        }
    }
}
