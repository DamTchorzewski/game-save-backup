using System.Reflection;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Desktop.Services;
using SaveVault.Infrastructure.Watcher;

namespace SaveVault.Desktop.ViewModels;

/// <summary>The pages of a configured app; built once the vault location is known.</summary>
public sealed record AppPages(LibraryViewModel Library, StorageViewModel Storage, GuardViewModel Guard,
    SyncMatrixViewModel Matrix, TreePageViewModel Tree);

/// <summary>The tabs of the phone layout's bottom bar.</summary>
public enum PhoneTab
{
    Library,
    Timeline,
    Guard,
    Cloud,
    Settings,
}

/// <summary>
/// The window: the first-run guide until it is finished, then the rail with Library, Version tree, Sync matrix, Guard,
/// Storage and Settings, the status pills and the global search of the top bar. A narrow window (the phone layout)
/// shows the same pages as five tabs of a bottom bar instead.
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
    [NotifyPropertyChangedFor(nameof(IsConfigured), nameof(HasTitleBar))]
    public partial LibraryViewModel? Library { get; set; }

    [ObservableProperty]
    public partial StorageViewModel? Storage { get; set; }

    [ObservableProperty]
    public partial GuardViewModel? Guard { get; set; }

    [ObservableProperty]
    public partial SyncMatrixViewModel? Matrix { get; set; }

    [ObservableProperty]
    public partial TreePageViewModel? Tree { get; set; }

    // ---- the phone layout ----------------------------------------------------------------------------------------

    /// <summary>The window is narrow: the bottom tab bar instead of the rail (set by the window).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTitleBar))]
    public partial bool IsPhone { get; set; }

    /// <summary>
    /// The app's top bar is the window's title bar: the window draws into the system title bar, which drags the window
    /// and keeps the minimise, maximise and close buttons. The phone layout and the first run keep the system one.
    /// </summary>
    public bool HasTitleBar => IsConfigured && !IsPhone && !IsFirstRun;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryTab), nameof(IsTimelineTab), nameof(IsGuardTab), nameof(IsCloudTab),
        nameof(IsSettingsTab))]
    public partial PhoneTab Tab { get; set; }

    public bool IsLibraryTab => Tab == PhoneTab.Library;

    public bool IsTimelineTab => Tab == PhoneTab.Timeline;

    public bool IsGuardTab => Tab == PhoneTab.Guard;

    public bool IsCloudTab => Tab == PhoneTab.Cloud;

    public bool IsSettingsTab => Tab == PhoneTab.Settings;

    /// <summary>The phone header's pill: "3 Guarded • Cloud Synced".</summary>
    public string PhonePill => $"{Library?.Guarded ?? 0} Guarded • " + (Matrix is not { CloudOn: true } matrix
        ? "Cloud Off"
        : matrix.PillFailed ? "Sync Failed" : matrix.Waiting > 0 ? $"{matrix.Waiting} Waiting" : "Cloud Synced");

    /// <summary>Shows a tab of the phone layout and loads what it shows.</summary>
    [RelayCommand]
    public async Task ShowTabAsync(PhoneTab tab)
    {
        if (!IsConfigured)
        {
            return;
        }

        Tab = tab;
        switch (tab)
        {
            case PhoneTab.Timeline:
                Tree?.Refresh();
                break;
            case PhoneTab.Guard:
                await Guard!.LoadAsync();
                await Storage!.LoadAsync();
                await Matrix!.LoadAsync();
                break;
            case PhoneTab.Cloud:
                await Matrix!.LoadAsync();
                break;
            case PhoneTab.Settings:
                Settings.RefreshWatcher();
                Settings.RefreshCloud();
                break;
            default:
                break;
        }
    }

    /// <summary>The window became narrow (or wide again): the phone tab follows the page shown, and back.</summary>
    partial void OnIsPhoneChanged(bool value)
    {
        if (!IsConfigured || IsFirstRun)
        {
            return;
        }

        if (value)
        {
            _ = ShowTabAsync(CurrentPage switch
            {
                TreePageViewModel => PhoneTab.Timeline,
                GuardViewModel or StorageViewModel => PhoneTab.Guard,
                SyncMatrixViewModel => PhoneTab.Cloud,
                SettingsViewModel => PhoneTab.Settings,
                _ => PhoneTab.Library,
            });
        }
        else
        {
            switch (Tab)
            {
                case PhoneTab.Timeline:
                    ShowTree();
                    break;
                case PhoneTab.Guard:
                    _ = ShowGuardAsync();
                    break;
                case PhoneTab.Cloud:
                    _ = ShowMatrixAsync();
                    break;
                case PhoneTab.Settings:
                    ShowSettings();
                    break;
                default:
                    ShowLibrary();
                    break;
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatcherPill))]
    public partial bool WatcherOn { get; set; }

    public string WatcherPill => WatcherOn ? "Watcher on" : "Watcher off";

    /// <summary>A flagged save the watcher found: the window shows it as a notification.</summary>
    public event Action<string, string>? Alert;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibrary), nameof(IsStorage), nameof(IsSettings), nameof(IsFirstRun),
        nameof(IsGuard), nameof(IsMatrix), nameof(IsTree), nameof(HasTitleBar))]
    public partial ObservableObject? CurrentPage { get; set; }

    /// <summary>The view moves the keyboard focus to the search box (Ctrl+F).</summary>
    public event Action? SearchRequested;

    public bool IsConfigured => Library is not null;

    public bool IsFirstRun => CurrentPage is FirstRunViewModel;

    public bool IsLibrary => CurrentPage is LibraryViewModel;

    public bool IsStorage => CurrentPage is StorageViewModel;

    public bool IsGuard => CurrentPage is GuardViewModel;

    public bool IsMatrix => CurrentPage is SyncMatrixViewModel;

    public bool IsTree => CurrentPage is TreePageViewModel;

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

    /// <summary>
    /// The page before (-1) or after (1) the current one on the rail, or the tab of the phone layout, wrapping around;
    /// for LB and RB.
    /// </summary>
    public void CyclePage(int step)
    {
        if (IsFirstRun || !IsConfigured)
        {
            return;
        }

        if (IsPhone)
        {
            _ = ShowTabAsync((PhoneTab)((((int)Tab + step) % 5 + 5) % 5));
            return;
        }

        var index = IsLibrary ? 0 : IsTree ? 1 : IsMatrix ? 2 : IsGuard ? 3 : IsStorage ? 4 : IsSettings ? 5 : 0;
        switch (((index + step) % 6 + 6) % 6)
        {
            case 0:
                ShowLibrary();
                break;
            case 1:
                ShowTree();
                break;
            case 2:
                _ = ShowMatrixAsync();
                break;
            case 3:
                _ = ShowGuardAsync();
                break;
            case 4:
                _ = ShowStorageAsync();
                break;
            default:
                ShowSettings();
                break;
        }
    }

    [RelayCommand]
    public void ShowTree()
    {
        if (Tree is not null)
        {
            Tree.Refresh();
            CurrentPage = Tree;
        }
    }

    [RelayCommand]
    public async Task ShowMatrixAsync()
    {
        if (Matrix is not null)
        {
            CurrentPage = Matrix;
            await Matrix.LoadAsync();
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
            await Matrix!.LoadAsync();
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
        Matrix = pages.Matrix;
        Tree = pages.Tree;
        void OpenGame(string key)
        {
            Library.Reveal(key);
            if (IsPhone)
            {
                _ = ShowTabAsync(PhoneTab.Timeline);
            }
            else
            {
                ShowLibrary();
            }
        }

        Guard.OpenGame = OpenGame;
        Matrix.OpenGame = OpenGame;
        Matrix.SetUp = () => Settings.SetUpCloudAsync();
        Matrix.AddPlace = () => Settings.AddPlaceAsync();
        Library.Opened += game => _ = ShowTabAsync(PhoneTab.Timeline);
        Library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LibraryViewModel.Summary))
            {
                OnPropertyChanged(nameof(PhonePill));
                _ = Matrix.LoadAsync();
            }
        };
        Matrix.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SyncMatrixViewModel.Pill))
            {
                OnPropertyChanged(nameof(PhonePill));
            }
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
