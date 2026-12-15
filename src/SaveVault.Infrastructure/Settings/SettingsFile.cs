using System.Text.Json;
using System.Text.Json.Serialization;

using SaveVault.Application.Watcher;
using SaveVault.Domain.Guard;

namespace SaveVault.Infrastructure.Settings;

public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

/// <summary>
/// The user's settings, shared by the desktop app and the watcher. Unknown or damaged settings fall back to the
/// defaults. Only the desktop app writes them; the watcher reads them when they change.
/// </summary>
public sealed record AppSettings
{
    public ThemeChoice Theme { get; init; } = ThemeChoice.System;

    /// <summary>Where the vault is; null: the default in the data folder.</summary>
    public string? VaultFolder { get; init; }

    /// <summary>The first-run guide was finished; it is not shown again.</summary>
    public bool FirstRunDone { get; init; }

    /// <summary>Back up a game after it closes.</summary>
    public bool BackupAfterExit { get; init; } = true;

    /// <summary>Back up while a game runs, every this many minutes; 0: never.</summary>
    public int BackupWhilePlayingMinutes { get; init; }

    /// <summary>Back up every game that is not running, every this many hours; 0: never.</summary>
    public int ScheduleHours { get; init; }

    public bool GuardEnabled { get; init; } = true;

    /// <summary>Flag a snapshot whose saves shrank by more than this percentage.</summary>
    public int GuardSizeDropPercent { get; init; } = 50;

    /// <summary>
    /// Cover art may be downloaded (Steam CDN, launcher URLs, SteamGridDB; docs/privacy.md). Off: only the art the
    /// launchers keep on this machine. Asked in the first run.
    /// </summary>
    public bool DownloadArt { get; init; }

    /// <summary>The watcher shows a desktop notification when a backup is flagged or fails.</summary>
    public bool Notifications { get; init; } = true;

    /// <summary>Closing the window leaves SaveVault in the tray.</summary>
    public bool CloseToTray { get; init; } = true;

    /// <summary>Where the encrypted copy goes; null: no cloud sync.</summary>
    public Cloud.CloudTarget? Cloud { get; init; }

    /// <summary>Sync after every backup the watcher or the app makes.</summary>
    public bool SyncAfterBackup { get; init; } = true;

    public WatcherOptions ToWatcherOptions() => new()
    {
        AfterExit = BackupAfterExit,
        WhilePlaying = BackupWhilePlayingMinutes > 0 ? TimeSpan.FromMinutes(BackupWhilePlayingMinutes) : null,
        Schedule = ScheduleHours > 0 ? TimeSpan.FromHours(ScheduleHours) : null,
    };

    public GuardOptions ToGuardOptions() => new()
    {
        Enabled = GuardEnabled,
        SizeDropShare = Math.Clamp(GuardSizeDropPercent, 10, 95) / 100.0,
    };
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>settings.json in the data folder, written atomically.</summary>
public sealed class SettingsFile(string path)
{
    public string Path { get; } = path;

    public AppSettings Load()
    {
        try
        {
            return File.Exists(Path)
                ? JsonSerializer.Deserialize(File.ReadAllText(Path), SettingsJson.Default.AppSettings) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, SettingsJson.Default.AppSettings));
        File.Move(temp, Path, overwrite: true);
    }
}
