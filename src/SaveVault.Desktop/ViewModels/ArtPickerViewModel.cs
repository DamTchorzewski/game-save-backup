using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Desktop.ViewModels;

/// <summary>One image to choose from, with its preview once it has loaded.</summary>
public sealed partial class ArtOption(ArtChoice choice) : ObservableObject
{
    public ArtChoice Choice { get; } = choice;

    [ObservableProperty]
    public partial Avalonia.Media.Imaging.Bitmap? Preview { get; set; }
}

/// <summary>
/// "Change art" for one game: images from SteamGridDB (with the user's key), a file of the user's, or back to the art
/// found automatically. Each kind (cover, hero, logo) is chosen on its own.
/// </summary>
public sealed partial class ArtPickerViewModel(DetectedGame game, IGameArt art) : ObservableObject
{
    public string Title => $"Art for {game.Title}";

    public ObservableCollection<ArtOption> Options { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCover), nameof(IsHero), nameof(IsLogo))]
    public partial ArtKind Kind { get; set; } = ArtKind.Cover;

    public bool IsCover => Kind == ArtKind.Cover;

    public bool IsHero => Kind == ArtKind.Hero;

    public bool IsLogo => Kind == ArtKind.Logo;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>Something was chosen or reset: the game page reloads its art.</summary>
    public bool Changed { get; private set; }

    [RelayCommand]
    public async Task ShowAsync(ArtKind kind)
    {
        Kind = kind;
        await LoadAsync();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsBusy = true;
        Options.Clear();
        Status = "";
        try
        {
            var choices = await art.ChoicesAsync(game, Kind, CancellationToken.None);
            foreach (var choice in choices)
            {
                Options.Add(new ArtOption(choice));
            }

            Status = choices.Count == 0
                ? "No images to choose from. Add your SteamGridDB key and turn on art downloads in Settings, or use a file of your own."
                : $"{choices.Count} images from SteamGridDB.";
            foreach (var option in Options.ToList())
            {
                if (await art.PreviewAsync(option.Choice.Thumbnail, CancellationToken.None) is { } bytes)
                {
                    using var stream = new MemoryStream(bytes);
                    option.Preview = new Avalonia.Media.Imaging.Bitmap(stream);
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or System.Text.Json.JsonException
                                       or TaskCanceledException)
        {
            Status = "SteamGridDB could not be reached: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public Task UseAsync(ArtOption? option) =>
        option is null ? Task.CompletedTask : SetAsync(option.Choice.Url, "Using the chosen image.");

    /// <summary>A file the user picked (PNG, JPEG, WebP or ICO).</summary>
    public Task UseFileAsync(string path) => SetAsync(path, $"Using {Path.GetFileName(path)}.");

    [RelayCommand]
    public async Task ResetAsync()
    {
        await art.ResetAsync(game, Kind, CancellationToken.None);
        Changed = true;
        Status = "Back to the art found automatically.";
    }

    private async Task SetAsync(string urlOrFile, string done)
    {
        IsBusy = true;
        try
        {
            await art.SetAsync(game, Kind, urlOrFile, CancellationToken.None);
            Changed = true;
            Status = done;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException
                                       or HttpRequestException)
        {
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
