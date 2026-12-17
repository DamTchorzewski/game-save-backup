using System.Reflection;

using Avalonia.Styling;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Desktop.Services;
using SaveVault.Infrastructure.Platform;
using SaveVault.Infrastructure.Settings;

namespace SaveVault.Desktop.ViewModels;

/// <summary>One option of a chip row: a value and its words.</summary>
public sealed record Choice(int Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Appearance, automatic backups and the guard, where the data lives, and the credits the manifest's licence asks for
/// (ADR 0003). Every change is saved at once; the watcher picks it up from settings.json.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsFile _file;
    private readonly Action<ThemeVariant> _applyTheme;
    private readonly IWatcherControl? _watcher;
    private readonly ICloud? _cloud;
    private readonly IDialogs? _dialogs;
    private readonly TimeProvider _time;
    private bool _loading = true;

    public SettingsViewModel(AppPaths paths, SettingsFile file, Action<ThemeVariant> applyTheme,
        IWatcherControl? watcher = null, ICloud? cloud = null, IDialogs? dialogs = null, TimeProvider? time = null)
    {
        _cloud = cloud;
        _dialogs = dialogs;
        _time = time ?? TimeProvider.System;
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(file);
        _file = file;
        _applyTheme = applyTheme;
        _watcher = watcher;
        var settings = file.Load();
        VaultFolder = Format.Home(settings.VaultFolder ?? paths.DefaultVault);
        DataFolder = Format.Home(paths.Data);
        CustomGamesFile = Format.Home(paths.CustomGames);
        Theme = settings.Theme;
        BackupAfterExit = settings.BackupAfterExit;
        WhilePlaying = Pick(WhilePlayingChoices, settings.BackupWhilePlayingMinutes);
        Schedule = Pick(ScheduleChoices, settings.ScheduleHours);
        GuardEnabled = settings.GuardEnabled;
        GuardSizeDrop = Pick(SizeDropChoices, settings.GuardSizeDropPercent);
        CloseToTray = settings.CloseToTray;
        Notifications = settings.Notifications;
        SyncAfterBackup = settings.SyncAfterBackup;
        DownloadArt = settings.DownloadArt;
        _steamGridDb = new SecretFile(paths.SteamGridDbKey);
        HasSteamGridDbKey = _steamGridDb.Load() is not null;
        _applyTheme(ToVariant(Theme));
        _loading = false;
        RefreshWatcher();
        RefreshCloud();
        if (_cloud is not null)
        {
            _cloud.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(RefreshCloud);
        }
    }

    /// <summary>Settings changed; the composition root passes the new guard thresholds on to the store.</summary>
    public event Action<AppSettings>? Changed;

    public IReadOnlyList<ThemeChoice> Themes { get; } = Enum.GetValues<ThemeChoice>();

    public IReadOnlyList<Choice> WhilePlayingChoices { get; } =
        [new(0, "Never"), new(15, "15 min"), new(30, "30 min"), new(60, "1 hour")];

    public IReadOnlyList<Choice> ScheduleChoices { get; } =
        [new(0, "Off"), new(6, "6 hours"), new(12, "12 hours"), new(24, "Daily")];

    public IReadOnlyList<Choice> SizeDropChoices { get; } =
        [new(30, "30%"), new(50, "50%"), new(70, "70%")];

    public string VaultFolder { get; }

    public string DataFolder { get; }

    public string CustomGamesFile { get; }

    public string Version { get; } = typeof(SettingsViewModel).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    [ObservableProperty]
    public partial ThemeChoice Theme { get; set; }

    [ObservableProperty]
    public partial bool BackupAfterExit { get; set; }

    [ObservableProperty]
    public partial Choice WhilePlaying { get; set; }

    [ObservableProperty]
    public partial Choice Schedule { get; set; }

    [ObservableProperty]
    public partial bool GuardEnabled { get; set; }

    [ObservableProperty]
    public partial Choice GuardSizeDrop { get; set; }

    [ObservableProperty]
    public partial bool CloseToTray { get; set; }

    [ObservableProperty]
    public partial bool Notifications { get; set; }

    // ---- the cloud ------------------------------------------------------------------------------------------------

    [ObservableProperty]
    public partial bool SyncAfterBackup { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand), nameof(DisconnectCloudCommand))]
    [NotifyPropertyChangedFor(nameof(CloudOff))]
    public partial bool CloudOn { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand))]
    public partial bool CloudBusy { get; set; }

    [ObservableProperty]
    public partial bool CloudLocked { get; set; }

    [ObservableProperty]
    public partial bool CloudFailed { get; set; }

    [ObservableProperty]
    public partial string CloudText { get; set; } = "";

    public bool CloudOff => !CloudOn;

    /// <summary>Every place of the cloud copy, the first one first.</summary>
    public System.Collections.ObjectModel.ObservableCollection<CloudPlace> CloudPlaces { get; } = [];

    public void RefreshCloud()
    {
        var targets = _cloud?.Targets ?? [];
        CloudOn = targets.Count > 0;
        CloudBusy = _cloud?.IsSyncing ?? false;
        CloudLocked = CloudOn && !_cloud!.IsUnlocked;
        var now = _time.GetUtcNow();
        CloudPlaces.Clear();
        foreach (var target in targets)
        {
            var status = _cloud!.StatusOf(target);
            CloudPlaces.Add(new CloudPlace(target, status?.Error is { } error
                ? $"The last sync failed: {error}"
                : status?.LastSuccess is { } last
                    ? $"Synced {Format.Relative(last, now)}, {Format.Plural(status.Snapshots, "snapshot")}"
                    : "Not synced yet", status?.Error is not null, RemovePlaceCommand));
        }

        CloudFailed = CloudPlaces.Any(p => p.IsFailed);
        var where = targets.Count == 1 ? Places.Name(targets[0]) : Format.Plural(targets.Count, "place");
        CloudText = targets.Count == 0
            ? "Off. Keep an encrypted copy in a folder, on a NAS or in a cloud drive; only you hold the key."
            : CloudLocked ? $"{where} · this computer needs the passphrase again."
            : CloudBusy ? $"{where} · syncing…"
            : CloudFailed ? $"{where} · a sync failed; see below."
            : $"{where} · end-to-end encrypted, the same copy in each.";
        AddPlaceCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Another place for the same encrypted copy: a NAS and a cloud drive at once.</summary>
    [RelayCommand(CanExecute = nameof(CanAddPlace))]
    public async Task AddPlaceAsync()
    {
        if (_cloud is null || _dialogs is null)
        {
            return;
        }

        await _dialogs.ShowCloudSetupAsync(new CloudSetupViewModel(_cloud) { AddingPlace = true });
        RefreshCloud();
    }

    private bool CanAddPlace() => CloudOn && !CloudLocked;

    [RelayCommand]
    public async Task RemovePlaceAsync(CloudPlace? place)
    {
        if (_cloud is null || place is null)
        {
            return;
        }

        var last = _cloud.Targets.Count == 1;
        if (_dialogs is not null && !await _dialogs.ConfirmAsync($"Stop syncing with {place.Name}?",
                last
                    ? "It is the only place: this computer stops syncing and forgets the key. The encrypted copy there stays."
                    : "The encrypted copy there stays as it is; the other places keep syncing.",
                "Remove"))
        {
            return;
        }

        _cloud.Remove(place.Target);
        RefreshCloud();
    }

    [RelayCommand]
    public async Task SetUpCloudAsync()
    {
        if (_cloud is null || _dialogs is null)
        {
            return;
        }

        var setup = new CloudSetupViewModel(_cloud);
        if (_cloud.Target is { } target)
        {
            // Unlocking again: the place is known.
            setup.UseFolder = target.Kind == Infrastructure.Cloud.CloudKind.Folder;
            setup.Folder = setup.UseFolder ? target.Location : "";
        }

        await _dialogs.ShowCloudSetupAsync(setup);
        RefreshCloud();
    }

    [RelayCommand(CanExecute = nameof(CanSync))]
    public async Task SyncNowAsync()
    {
        try
        {
            await _cloud!.SyncAsync(null, CancellationToken.None);
        }
        catch (Exception ex) when (ex is Storage.VaultException or IOException or HttpRequestException)
        {
            // cloud.json holds the error; RefreshCloud shows it.
        }

        RefreshCloud();
    }

    private bool CanSync() => CloudOn && !CloudBusy;

    [RelayCommand(CanExecute = nameof(CloudOn))]
    public async Task DisconnectCloudAsync()
    {
        if (_dialogs is not null && !await _dialogs.ConfirmAsync("Turn off cloud sync?",
                "This computer stops syncing and forgets the key. The encrypted copy in the cloud stays, and any computer with the passphrase can still open it.",
                "Turn off"))
        {
            return;
        }

        _cloud?.Disconnect();
        RefreshCloud();
    }

    partial void OnSyncAfterBackupChanged(bool value) => Save();

    // ---- the watcher ---------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartWatcherCommand), nameof(StopWatcherCommand))]
    public partial bool WatcherRunning { get; set; }

    [ObservableProperty]
    public partial string WatcherText { get; set; } = "";

    [ObservableProperty]
    public partial bool WatcherAutostart { get; set; }

    public bool WatcherInstalled => _watcher?.IsInstalled ?? false;

    public void RefreshWatcher()
    {
        if (_watcher is null)
        {
            WatcherText = "Not available in this build.";
            return;
        }

        _watcher.Refresh();
        WatcherRunning = _watcher.IsRunning;
        _loading = true;
        WatcherAutostart = _watcher.Autostart;
        _loading = false;
        var status = _watcher.Status;
        WatcherText = WatcherRunning
            ? status!.Playing.Count > 0
                ? $"Running · {string.Join(", ", status.Playing)} in play"
                : $"Running · watching {Format.Plural(status!.WatchedGames, "game")}"
            : WatcherInstalled
                ? "Not running. Backups happen only when you ask."
                : "The watcher is not installed next to the app (a development build?).";
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    public async Task StartWatcherAsync()
    {
        _watcher?.Launch();
        await Task.Delay(1500);
        RefreshWatcher();
    }

    [RelayCommand(CanExecute = nameof(WatcherRunning))]
    public void StopWatcher()
    {
        _watcher?.Shutdown();
        RefreshWatcher();
    }

    private bool CanStart() => !WatcherRunning && WatcherInstalled;

    partial void OnWatcherAutostartChanged(bool value)
    {
        if (!_loading && _watcher is not null)
        {
            _watcher.Autostart = value;
        }
    }

    partial void OnThemeChanged(ThemeChoice value)
    {
        _applyTheme(ToVariant(value));
        Save();
    }

    partial void OnBackupAfterExitChanged(bool value) => Save();

    partial void OnWhilePlayingChanged(Choice value) => Save();

    partial void OnScheduleChanged(Choice value) => Save();

    partial void OnGuardEnabledChanged(bool value) => Save();

    partial void OnGuardSizeDropChanged(Choice value) => Save();

    partial void OnCloseToTrayChanged(bool value) => Save();

    partial void OnNotificationsChanged(bool value) => Save();

    // ---- art -----------------------------------------------------------------------------------------------------

    private readonly SecretFile _steamGridDb;

    /// <summary>Art may be downloaded (docs/privacy.md lists the hosts).</summary>
    [ObservableProperty]
    public partial bool DownloadArt { get; set; }

    [ObservableProperty]
    public partial bool HasSteamGridDbKey { get; set; }

    /// <summary>The key being typed; never shown back once saved.</summary>
    [ObservableProperty]
    public partial string SteamGridDbKeyInput { get; set; } = "";

    public string SteamGridDbText => HasSteamGridDbKey
        ? "Your key is saved, protected for your user account. Covers of games Steam does not know come from SteamGridDB."
        : "Optional: your own free API key from steamgriddb.com (Preferences → API) finds art for games Steam does not know.";

    partial void OnDownloadArtChanged(bool value) => Save();

    partial void OnHasSteamGridDbKeyChanged(bool value) => OnPropertyChanged(nameof(SteamGridDbText));

    [RelayCommand]
    public void SaveSteamGridDbKey()
    {
        if (string.IsNullOrWhiteSpace(SteamGridDbKeyInput))
        {
            return;
        }

        _steamGridDb.Save(SteamGridDbKeyInput);
        SteamGridDbKeyInput = "";
        HasSteamGridDbKey = true;
    }

    [RelayCommand]
    public void RemoveSteamGridDbKey()
    {
        _steamGridDb.Save(null);
        HasSteamGridDbKey = false;
    }

    private void Save()
    {
        if (_loading)
        {
            return;
        }

        var settings = _file.Load() with
        {
            Theme = Theme,
            BackupAfterExit = BackupAfterExit,
            BackupWhilePlayingMinutes = WhilePlaying?.Value ?? 0,
            ScheduleHours = Schedule?.Value ?? 0,
            GuardEnabled = GuardEnabled,
            GuardSizeDropPercent = GuardSizeDrop?.Value ?? 50,
            CloseToTray = CloseToTray,
            Notifications = Notifications,
            SyncAfterBackup = SyncAfterBackup,
            DownloadArt = DownloadArt,
        };
        _file.Save(settings);
        Changed?.Invoke(settings);
    }

    private static Choice Pick(IReadOnlyList<Choice> choices, int value) =>
        choices.FirstOrDefault(c => c.Value == value) ?? choices[0];

    public static ThemeVariant ToVariant(ThemeChoice choice) => choice switch
    {
        ThemeChoice.Light => ThemeVariant.Light,
        ThemeChoice.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}

/// <summary>A place of the cloud copy on the settings card.</summary>
public sealed record CloudPlace(Infrastructure.Cloud.CloudTarget Target, string Text, bool IsFailed,
    System.Windows.Input.ICommand Remove)
{
    public string Name => Places.Name(Target);

    public string Kind => Places.Kind(Target);
}
