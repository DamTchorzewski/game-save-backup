using System.Reflection;

using Avalonia.Styling;

using CommunityToolkit.Mvvm.ComponentModel;

using SaveVault.Desktop.Services;
using SaveVault.Infrastructure.Platform;

namespace SaveVault.Desktop.ViewModels;

/// <summary>Appearance, where the data lives, and the credits the manifest's licence asks for (ADR 0003).</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsFile _file;
    private readonly Action<ThemeVariant> _applyTheme;

    public SettingsViewModel(AppPaths paths, SettingsFile file, Action<ThemeVariant> applyTheme)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(file);
        _file = file;
        _applyTheme = applyTheme;
        VaultFolder = Format.Home(file.Load().VaultFolder ?? paths.DefaultVault);
        DataFolder = Format.Home(paths.Data);
        CustomGamesFile = Format.Home(paths.CustomGames);
        Theme = file.Load().Theme;
        _applyTheme(ToVariant(Theme));
    }

    public IReadOnlyList<ThemeChoice> Themes { get; } = Enum.GetValues<ThemeChoice>();

    public string VaultFolder { get; }

    public string DataFolder { get; }

    public string CustomGamesFile { get; }

    public string Version { get; } = typeof(SettingsViewModel).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    [ObservableProperty]
    public partial ThemeChoice Theme { get; set; }

    partial void OnThemeChanged(ThemeChoice value)
    {
        _applyTheme(ToVariant(value));
        _file.Save(_file.Load() with { Theme = value });
    }

    public static ThemeVariant ToVariant(ThemeChoice choice) => choice switch
    {
        ThemeChoice.Light => ThemeVariant.Light,
        ThemeChoice.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}
