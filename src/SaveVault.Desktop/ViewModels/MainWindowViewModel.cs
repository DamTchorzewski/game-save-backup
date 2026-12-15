using System.Reflection;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SaveVault.Desktop.ViewModels;

/// <summary>The pages of a configured app; built once the vault location is known.</summary>
public sealed record AppPages(LibraryViewModel Library, StorageViewModel Storage);

/// <summary>
/// The window: the first-run guide until it is finished, then the rail with Library, Storage and Settings, the status
/// pills and the global search of the top bar.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly Func<string, AppPages> _createPages;
    private bool _started;

    public MainWindowViewModel(SettingsViewModel settings, Func<string, AppPages> createPages,
        Func<Action<string>, FirstRunViewModel>? firstRun, string vaultFolder)
    {
        ArgumentNullException.ThrowIfNull(createPages);
        Settings = settings;
        _createPages = createPages;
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
    [NotifyPropertyChangedFor(nameof(IsLibrary), nameof(IsStorage), nameof(IsSettings), nameof(IsFirstRun))]
    public partial ObservableObject? CurrentPage { get; set; }

    /// <summary>The view moves the keyboard focus to the search box (Ctrl+F).</summary>
    public event Action? SearchRequested;

    public bool IsConfigured => Library is not null;

    public bool IsFirstRun => CurrentPage is FirstRunViewModel;

    public bool IsLibrary => CurrentPage is LibraryViewModel;

    public bool IsStorage => CurrentPage is StorageViewModel;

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
    public void ShowSettings()
    {
        if (IsConfigured)
        {
            CurrentPage = Settings;
        }
    }

    /// <summary>Builds the pages for the chosen vault and shows the library.</summary>
    private void Open(string vaultFolder)
    {
        var pages = _createPages(vaultFolder);
        Library = pages.Library;
        Storage = pages.Storage;
        FirstRun = null;
        OnPropertyChanged(nameof(FirstRun));
        CurrentPage = Library;
        if (_started)
        {
            _ = Library.ScanCommand.ExecuteAsync(null);
        }
    }
}
