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
    private bool _loading = true;

    public SettingsViewModel(AppPaths paths, SettingsFile file, Action<ThemeVariant> applyTheme,
        IWatcherControl? watcher = null)
    {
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
        _applyTheme(ToVariant(Theme));
        _loading = false;
        RefreshWatcher();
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
