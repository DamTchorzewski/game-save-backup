using System.Text.Json;
using System.Text.Json.Serialization;

namespace SaveVault.Desktop.Services;

public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

/// <summary>The desktop app's settings. Unknown or damaged settings fall back to the defaults.</summary>
public sealed record AppSettings
{
    public ThemeChoice Theme { get; init; } = ThemeChoice.System;

    /// <summary>Where the vault is; null: the default in the data folder.</summary>
    public string? VaultFolder { get; init; }

    /// <summary>The first-run guide was finished; it is not shown again.</summary>
    public bool FirstRunDone { get; init; }
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>settings.json in the data folder, written atomically.</summary>
public sealed class SettingsFile(string path)
{
    public AppSettings Load()
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJson.Default.AppSettings) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, SettingsJson.Default.AppSettings));
        File.Move(temp, path, overwrite: true);
    }
}
