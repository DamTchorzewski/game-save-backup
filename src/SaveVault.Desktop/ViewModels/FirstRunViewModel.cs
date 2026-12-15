using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Application.Games;
using SaveVault.Desktop.Services;

namespace SaveVault.Desktop.ViewModels;

/// <summary>A launcher found on the first run, with how many games it has.</summary>
public sealed record LauncherSummary(string Name, int Games, int WithSaves)
{
    public string Text => $"{Format.Plural(Games, "game")}, {WithSaves} with saves";
}

/// <summary>
/// The first start: what SaveVault found on this computer, then where the backups go. Encryption and cloud come with
/// their own setup (M5); nothing here is asked that SaveVault cannot use yet.
/// </summary>
public sealed partial class FirstRunViewModel(IGameScanner scanner, string defaultVault, Action<string> finish)
    : ObservableObject
{
    public ObservableCollection<LauncherSummary> Launchers { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWelcome), nameof(IsVault), nameof(StepText))]
    public partial int Step { get; set; }

    [ObservableProperty]
    public partial bool IsScanning { get; set; }

    [ObservableProperty]
    public partial string Found { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VaultFolderText))]
    public partial string VaultFolder { get; set; } = defaultVault;

    public string VaultFolderText => Format.Home(VaultFolder);

    public bool IsWelcome => Step == 0;

    public bool IsVault => Step == 1;

    /// <summary>The first-run choice "Download cover art" (docs/privacy.md); on unless the user turns it off.</summary>
    [ObservableProperty]
    public partial bool DownloadArt { get; set; } = true;

    /// <summary>Called with the art choice when the first run is finished.</summary>
    public Action<bool>? SaveDownloadArt { get; init; }

    public string StepText => $"Step {Step + 1} of 2";

    [RelayCommand]
    public async Task DetectAsync()
    {
        IsScanning = true;
        try
        {
            var result = await scanner.RunAsync(new ScanOptions(), CancellationToken.None);
            Launchers.Clear();
            foreach (var group in result.Games
                         .GroupBy(g => g.Installation?.Launcher ?? "Saves of removed games")
                         .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                Launchers.Add(new LauncherSummary(group.Key, group.Count(), group.Count(g => g.HasSaves)));
            }

            var withSaves = result.Games.Count(g => g.HasSaves);
            Found = withSaves == 0
                ? "No saves found yet. That is fine: SaveVault finds games as you install and play them."
                : $"SaveVault found saves of {Format.Plural(withSaves, "game")} on this computer.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Found = "Detection failed: " + ex.Message;
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    public void Next() => Step = 1;

    [RelayCommand]
    public void Back() => Step = 0;

    [RelayCommand]
    public void Finish()
    {
        SaveDownloadArt?.Invoke(DownloadArt);
        finish(VaultFolder);
    }
}
