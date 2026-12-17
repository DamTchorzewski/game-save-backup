using Microsoft.Extensions.Logging.Abstractions;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Games;
using SaveVault.Infrastructure.Platform;

namespace SaveVault.Cli.Tests;

public sealed class CliTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "savevault-cli-tests", Guid.NewGuid().ToString("N"));

    public CliTests() => Directory.CreateDirectory(_root);

    private string Vault => Path.Combine(_root, "vault");

    private string Live => Path.Combine(_root, "live");

    [Fact]
    public async Task Backup_change_restore_and_check()
    {
        Directory.CreateDirectory(Live);
        await File.WriteAllTextAsync(Path.Combine(Live, "slot.sav"), "level 1", TestContext.Current.CancellationToken);

        Assert.Equal(0, (await Run("vault", "init")).Code);
        var backup = await Run("backup", "--source", $"saves={Live}", "--tag", "first");
        Assert.Equal(0, backup.Code);
        var id = backup.Output.Split(' ', ':')[1];

        await File.WriteAllTextAsync(Path.Combine(Live, "slot.sav"), "level 9", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(Live, "extra.tmp"), "x", TestContext.Current.CancellationToken);
        var restore = await Run("restore", id, "--target", $"saves={Live}");

        Assert.Equal(0, restore.Code);
        Assert.Contains("Safety snapshot", restore.Output, StringComparison.Ordinal);
        Assert.Equal("level 1", await File.ReadAllTextAsync(Path.Combine(Live, "slot.sav"), TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(Live, "extra.tmp")));
        var list = await Run("snapshots");
        Assert.Equal(2, list.Output.Trim().Split('\n').Length);
        Assert.Equal(0, (await Run("check", "--read-data")).Code);
    }

    [Fact]
    public async Task The_cloud_copy_goes_to_every_place_added_and_stops_for_one_removed()
    {
        Directory.CreateDirectory(Live);
        await File.WriteAllTextAsync(Path.Combine(Live, "slot.sav"), "level 3", TestContext.Current.CancellationToken);
        await Run("vault", "init");
        await Run("backup", "--source", $"saves={Live}");
        var nas = Path.Combine(_root, "nas");
        var usb = Path.Combine(_root, "usb");
        Environment.SetEnvironmentVariable(CloudCommands.PassphraseVariable, "moss marrow lantern");
        try
        {
            Assert.Equal(0, (await Run("cloud", "setup", nas)).Code);
        }
        finally
        {
            Environment.SetEnvironmentVariable(CloudCommands.PassphraseVariable, null);
        }

        Assert.Equal(0, (await Run("cloud", "add", usb)).Code);
        Assert.Equal(1, (await Run("cloud", "add", usb)).Code);
        var sync = await Run("cloud", "sync");
        Assert.Equal(0, sync.Code);
        Assert.Contains($"Synced with {nas}", sync.Output, StringComparison.Ordinal);
        Assert.Contains($"Synced with {usb}", sync.Output, StringComparison.Ordinal);
        Assert.True(Directory.EnumerateFiles(usb, "*", SearchOption.AllDirectories).Count() > 2);

        Assert.Equal(0, (await Run("cloud", "remove", usb)).Code);
        var status = await Run("cloud", "status");
        Assert.Contains(nas, status.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(usb, status.Output, StringComparison.Ordinal);
        Assert.Equal(1, (await Run("cloud", "remove", usb)).Code);
    }

    [Fact]
    public async Task Errors_are_one_line_and_exit_code_1()
    {
        var result = await Run("snapshots");

        Assert.Equal(1, result.Code);
        Assert.StartsWith("error: ", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_damaged_vault_fails_the_check_with_exit_code_2()
    {
        Directory.CreateDirectory(Live);
        await File.WriteAllBytesAsync(Path.Combine(Live, "a"), new byte[5000], TestContext.Current.CancellationToken);
        await Run("vault", "init");
        await Run("backup", "--source", $"s={Live}");
        foreach (var pack in Directory.EnumerateFiles(Path.Combine(Vault, "packs"), "*", SearchOption.AllDirectories))
        {
            File.Delete(pack);
        }

        Assert.Equal(2, (await Run("check")).Code);
    }

    [Fact]
    public async Task Games_lists_detected_games_and_their_paths()
    {
        var save = Path.Combine(_root, "saves", "Hollow Depths");
        Directory.CreateDirectory(save);
        await File.WriteAllTextAsync(Path.Combine(save, "slot1.sav"), "hp=3", TestContext.Current.CancellationToken);
        var install = new InstalledGame("Hollow Depths", Store.Steam, "Steam", "4242",
            PathText.Join(_root, "steam", "steamapps", "common", "Hollow Depths"));
        var manifest = new Manifest(
        [
            new ManifestGame("Hollow Depths",
                [new ManifestPath(PathText.Join(SavePathResolver.Escape(_root)!, "saves", "<game>"), [SaveKind.Save], [])],
                [], [4242], []),
        ]);
        var scanner = new ScanGames(
            [new FixedDetector(install)], new FixedManifest(manifest), new FixedManifest(manifest),
            new FileSystemGlobber(), new SavePathResolver(new SystemFolders(
                OperatingSystem.IsWindows() ? HostOs.Windows : HostOs.Linux, "/nonexistent", "user")),
            NullLogger<ScanGames>.Instance);

        var result = await Run(scanner, "games", "--paths", "hollow");

        Assert.Equal(0, result.Code);
        Assert.Contains("Hollow Depths", result.Output, StringComparison.Ordinal);
        Assert.Contains("Steam", result.Output, StringComparison.Ordinal);
        Assert.Contains(PathText.Normalize(save), result.Output, StringComparison.Ordinal);
        Assert.Contains("1 games, 1 with saves", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Games_are_backed_up_by_title_and_profiles_are_managed_from_the_cli()
    {
        var save = Path.Combine(_root, "saves", "Hollow Depths");
        Directory.CreateDirectory(save);
        await File.WriteAllTextAsync(Path.Combine(save, "slot1.sav"), "hp=3", TestContext.Current.CancellationToken);
        var scanner = HollowDepths();

        var backup = await Run(scanner, "backup", "--game", "hollow");
        Assert.Equal(0, backup.Code);
        Assert.Contains("Hollow Depths: snapshot", backup.Output, StringComparison.Ordinal);
        Assert.Contains("unchanged", (await Run(scanner, "backup", "-g", "Hollow Depths")).Output, StringComparison.Ordinal);
        Assert.Equal(1, (await Run(scanner, "backup", "--game", "nothing like it")).Code);
        Assert.Equal(1, (await Run(scanner, "backup")).Code);

        Assert.Equal(0, (await Run(scanner, "profiles", "create", "hollow", "Speedrun")).Code);
        await File.WriteAllTextAsync(Path.Combine(save, "slot1.sav"), "hp=1", TestContext.Current.CancellationToken);
        Assert.Equal(0, (await Run(scanner, "backup", "--game", "hollow")).Code);
        var switched = await Run(scanner, "profiles", "switch", "hollow", "Main");
        Assert.Equal(0, switched.Code);
        Assert.Equal("hp=3", await File.ReadAllTextAsync(Path.Combine(save, "slot1.sav"), TestContext.Current.CancellationToken));

        Assert.Equal(0, (await Run(scanner, "profiles", "rename", "hollow", "Speedrun", "Any%")).Code);
        Assert.Equal(0, (await Run(scanner, "profiles", "retention", "hollow", "Main", "--keep-last", "5")).Code);
        var list = await Run(scanner, "profiles", "hollow");
        Assert.Contains("* Main", list.Output, StringComparison.Ordinal);
        Assert.Contains("keeps the newest 5", list.Output, StringComparison.Ordinal);
        Assert.Contains("Any%", list.Output, StringComparison.Ordinal);

        var deleted = await Run(scanner, "profiles", "delete", "hollow", "Any%");
        Assert.Equal(0, deleted.Code);
        Assert.DoesNotContain("Any%", (await Run(scanner, "profiles", "hollow")).Output, StringComparison.Ordinal);
        Assert.Equal(1, (await Run(scanner, "profiles", "delete", "hollow", "Main")).Code);
    }

    [Fact]
    public async Task Xbox_list_reads_an_empty_folder_without_error()
    {
        Directory.CreateDirectory(Live);
        var result = await Run("xbox", "list", Live);
        Assert.Equal(0, result.Code);
        Assert.Contains("0 files", result.Output, StringComparison.Ordinal);
    }

    private ScanGames HollowDepths()
    {
        var install = new InstalledGame("Hollow Depths", Store.Steam, "Steam", "4242",
            PathText.Join(_root, "steam", "steamapps", "common", "Hollow Depths"));
        var manifest = new Manifest(
        [
            new ManifestGame("Hollow Depths",
                [new ManifestPath(PathText.Join(SavePathResolver.Escape(_root)!, "saves", "<game>"), [SaveKind.Save], [])],
                [], [4242], []),
        ]);
        return new ScanGames(
            [new FixedDetector(install)], new FixedManifest(manifest), new FixedManifest(manifest),
            new FileSystemGlobber(), new SavePathResolver(new SystemFolders(
                OperatingSystem.IsWindows() ? HostOs.Windows : HostOs.Linux, "/nonexistent", "user")),
            NullLogger<ScanGames>.Instance);
    }

    private Task<(int Code, string Output, string Error)> Run(params string[] args) => Run(null, args);

    private async Task<(int Code, string Output, string Error)> Run(ScanGames? scanner, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await CliApp.RunAsync(["--vault", Vault, .. args], output, error,
            new AppPaths(Path.Combine(_root, "data"), Path.Combine(_root, "cache")),
            scanner is null ? null : () => scanner, TestContext.Current.CancellationToken);
        return (code, output.ToString(), error.ToString());
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

internal sealed class FixedDetector(params InstalledGame[] games) : ILauncherDetector
{
    public string Name => "Fixed";

    public Task<IReadOnlyList<InstalledGame>> DetectAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InstalledGame>>(games);
}

internal sealed class FixedManifest(Manifest manifest) : IManifestSource, ICustomGameSource
{
    public Task<Manifest> GetAsync(bool refresh, CancellationToken cancellationToken) => Task.FromResult(manifest);

    Task<IReadOnlyList<ManifestGame>> ICustomGameSource.GetAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ManifestGame>>([]);
}
