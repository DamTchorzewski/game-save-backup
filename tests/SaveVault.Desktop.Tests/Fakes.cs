using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using SaveVault.Application.Games;
using SaveVault.Desktop.Services;
using SaveVault.Desktop.ViewModels;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Cloud;
using SaveVault.Infrastructure.Platform;
using SaveVault.Infrastructure.Saves;
using SaveVault.Infrastructure.Settings;
using SaveVault.Infrastructure.Watcher;
using SaveVault.Storage;

namespace SaveVault.Desktop.Tests;

/// <summary>A scan that always finds the same games.</summary>
internal sealed class FakeScanner(IReadOnlyList<DetectedGame> games) : IGameScanner
{
    public int Runs { get; private set; }

    public Task<ScanResult> RunAsync(ScanOptions options, CancellationToken cancellationToken)
    {
        Runs++;
        return Task.FromResult(new ScanResult(games, [], 52_000, TimeSpan.FromMilliseconds(5)));
    }
}

/// <summary>A watcher whose status the test writes.</summary>
internal sealed class FakeWatcher : IWatcherControl
{
    public WatcherStatus? Status { get; set; }

    public bool IsRunning { get; set; }

    public bool IsInstalled => true;

    public bool Autostart { get; set; }

    public void Refresh()
    {
    }

    public void Launch() => IsRunning = true;

    public void Shutdown() => IsRunning = false;
}

/// <summary>Answers every question with <see cref="Answer"/> and remembers what was asked.</summary>
internal sealed class FakeDialogs : IDialogs
{
    public bool Answer { get; set; } = true;

    public List<RestorePreview> Restores { get; } = [];

    public List<string> Questions { get; } = [];

    public Task<bool> ConfirmRestoreAsync(RestorePreview preview)
    {
        Restores.Add(preview);
        return Task.FromResult(Answer);
    }

    /// <summary>What the test does in the cloud setup while it is open.</summary>
    public Func<CloudSetupViewModel, Task>? CloudSetup { get; set; }

    public async Task ShowCloudSetupAsync(CloudSetupViewModel model)
    {
        if (CloudSetup is not null)
        {
            await CloudSetup(model);
        }
    }

    public List<ArtPickerViewModel> ArtPickers { get; } = [];

    /// <summary>What the test does in "Change art" while it is open.</summary>
    public Func<ArtPickerViewModel, Task>? OnArtPicker { get; set; }

    public async Task ShowArtPickerAsync(ArtPickerViewModel model)
    {
        ArtPickers.Add(model);
        await model.LoadAsync();
        if (OnArtPicker is not null)
        {
            await OnArtPicker(model);
        }
    }

    /// <summary>What the text prompts answer; null cancels.</summary>
    public string? Text { get; set; }

    public Task<string?> AskTextAsync(string title, string message, string placeholder, string confirm)
    {
        Questions.Add(title);
        return Task.FromResult(Text);
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirm)
    {
        Questions.Add(title);
        return Task.FromResult(Answer);
    }
}

/// <summary>
/// A throw-away home for one test: app data, a vault, and save folders of fictional games (DESIGN.md: no real game
/// names or art in tests and screenshots).
/// </summary>
internal sealed class Sandbox : IDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 12, 15, 19, 30, 0, TimeSpan.Zero);

    public Sandbox()
    {
        Root = Path.Combine(Path.GetTempPath(), "savevault-ui-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Root);
        Paths = new AppPaths(Path.Combine(Root, "data"), Path.Combine(Root, "cache"));
    }

    public string Root { get; }

    public AppPaths Paths { get; }

    public FakeTimeProvider Time { get; } = new(Now.AddDays(-10));

    public FakeDialogs Dialogs { get; } = new();

    public FakeWatcher Watcher { get; } = new();

    private FakeArt? _art;

    /// <summary>Drawn art for the fictional games; none until a test adds titles to WithArt.</summary>
    public FakeArt Art => _art ??= new FakeArt(Path.Combine(Root, "art"));

    private static readonly HttpClient Http = new();
    private CloudControl? _cloud;

    /// <summary>The real cloud service; with a folder as the cloud nothing leaves the machine.</summary>
    public CloudControl Cloud => _cloud ??= new CloudControl(
        new CloudService(Paths, Http, Time, NullLogger<CloudService>.Instance), new SettingsFile(Paths.Settings),
        () => new SettingsFile(Paths.Settings).Load().VaultFolder ?? Paths.DefaultVault, NullLogger<CloudControl>.Instance);

    public List<DetectedGame> Games { get; } = [];

    public VaultSaveStore OpenStore(string vault) => new(vault, new VaultOptions { Time = Time });

    /// <summary>A game whose save folder holds <paramref name="files"/> (name → size in bytes).</summary>
    public DetectedGame AddGame(string title, string launcher, IReadOnlyDictionary<string, int> files,
        string? prefix = null)
    {
        var folder = Path.Combine(Root, "saves", title.Replace(' ', '_'));
        Directory.CreateDirectory(folder);
        var seed = title.Length;
        foreach (var (name, size) in files)
        {
            var bytes = new byte[size];
            new Random(seed++).NextBytes(bytes);
            File.WriteAllBytes(Path.Combine(folder, name), bytes);
        }

        var game = new DetectedGame(title,
            new InstalledGame(title, launcher == "Steam" ? Domain.Games.Store.Steam : Domain.Games.Store.Other, launcher, null,
                "/games/" + title.Replace(' ', '-'), WinePrefix: prefix),
            [new SaveLocation(folder.Replace('\\', '/'), SaveKind.Save, IsDirectory: true)]);
        Games.Add(game);
        return game;
    }

    /// <summary>Changes a few bytes of a save file, as a game does when it saves.</summary>
    public static void Touch(DetectedGame game, string file, int at, string text)
    {
        var path = Path.Combine(game.Locations[0].Path, file);
        using var stream = File.OpenWrite(path);
        stream.Position = at;
        stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
    }

    /// <summary>The settings of a user who finished the first run.</summary>
    public void FinishFirstRun()
    {
        var file = new SettingsFile(Paths.Settings);
        file.Save(file.Load() with { FirstRunDone = true });
    }

    public void Dispose()
    {
        _cloud?.Dispose();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
