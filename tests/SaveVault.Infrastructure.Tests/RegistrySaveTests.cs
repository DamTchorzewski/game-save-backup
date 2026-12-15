using System.Text;

using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Saves;
using SaveVault.Infrastructure.Saves.Registry;

namespace SaveVault.Infrastructure.Tests;

/// <summary>Saves kept in the registry (docs/registry-saves.md): the export format, Wine prefixes, the Windows registry.</summary>
public sealed class RegistrySaveTests : IDisposable
{
    private const string UserReg = """
        WINE REGISTRY Version 2
        ;; All keys relative to \\User\\S-1-5-21-0-0-0-1000

        #arch=win64

        [Software\\Mosslight Studio\\Lanternfall] 1765000000
        #time=1dc4f2a8b9c0d00
        "Slot1"=hex:01,02,03,04
        "Level"=dword:00000007
        "Name"="Wren"

        [Software\\Mosslight Studio\\Lanternfall\\Options] 1765000000
        "Volume"=dword:00000005

        [Software\\Wine] 1765000000
        "Version"="win10"

        """;

    private static readonly byte[] SlotBytes = [1, 2, 3];

    private static readonly string[] Lines = ["a", "b"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "savevault-registry-tests", Guid.NewGuid().ToString("N"));

    public RegistrySaveTests() => Directory.CreateDirectory(Prefix);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Prefix => Path.Combine(_root, "pfx");

    private string UserRegPath => Path.Combine(Prefix, "user.reg");

    private RegistryLocation WineKey => new("HKEY_CURRENT_USER/Software/Mosslight Studio/Lanternfall", SaveKind.Save, Prefix);

    [Fact]
    public void The_export_format_round_trips_every_value_type()
    {
        RegistryKeyData[] keys =
        [
            new(@"HKEY_CURRENT_USER\Software\Game", [
                new RegistryValue("", RegistryValue.String, RegistryText.Utf16("default")),
                new RegistryValue("Quote \"and\" slash \\", RegistryValue.String, RegistryText.Utf16(@"C:\Saves\""x""")),
                new RegistryValue("Level", RegistryValue.DWord, BitConverter.GetBytes(7u)),
                new RegistryValue("Big", RegistryValue.QWord, BitConverter.GetBytes(long.MaxValue)),
                new RegistryValue("Blob", RegistryValue.Binary, [0, 1, 254, 255]),
                new RegistryValue("Path", RegistryValue.ExpandString, RegistryText.Utf16("%APPDATA%\\Game")),
                new RegistryValue("Lines", RegistryValue.MultiString, Encoding.Unicode.GetBytes("a\0b\0\0")),
                new RegistryValue("Odd", RegistryValue.String, [0x41, 0x00]),
                new RegistryValue("Empty", RegistryValue.Binary, []),
            ]),
            new(@"HKEY_CURRENT_USER\Software\Game\Sub", []),
        ];

        var bytes = RegistryText.Write(keys);
        var read = RegistryText.Read(bytes);

        Assert.StartsWith(RegistryText.Header, Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        Assert.Equal(bytes, RegistryText.Write(read));
        Assert.Equal(2, read.Count);
        var values = read[0].Values.ToDictionary(v => v.Name);
        foreach (var value in keys[0].Values)
        {
            Assert.Equal(value.Type, values[value.Name].Type);
            Assert.Equal(value.Data, values[value.Name].Data);
        }
    }

    [Fact]
    public void A_wine_export_holds_the_key_and_its_subkeys_only_and_an_import_replaces_them()
    {
        File.WriteAllText(UserRegPath, UserReg);
        var store = new PlatformRegistryStore();

        var export = store.Export(WineKey)!;
        var text = Encoding.UTF8.GetString(export);
        Assert.True(store.Exists(WineKey));
        Assert.Contains("\"Slot1\"=hex:01,02,03,04", text, StringComparison.Ordinal);
        Assert.Contains("Options", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Wine]", text, StringComparison.Ordinal);

        // The game overwrites its slot and adds a subkey; the import puts the old key back and keeps the rest.
        File.WriteAllText(UserRegPath, UserReg.Replace("01,02,03,04", "ff,ff", StringComparison.Ordinal)
                                       + "[Software\\\\Mosslight Studio\\\\Lanternfall\\\\Cheats] 1765000001\n\"God\"=dword:00000001\n");
        store.Import(WineKey, export);

        var after = File.ReadAllText(UserRegPath);
        Assert.Contains("\"Slot1\"=hex:01,02,03,04", after, StringComparison.Ordinal);
        Assert.DoesNotContain("Cheats", after, StringComparison.Ordinal);
        Assert.Contains("[Software\\\\Wine]", after, StringComparison.Ordinal);
        Assert.StartsWith("WINE REGISTRY Version 2", after, StringComparison.Ordinal);
        Assert.Equal(export, store.Export(WineKey));
    }

    [Fact]
    public void A_missing_key_or_prefix_exports_nothing()
    {
        var store = new PlatformRegistryStore();
        Assert.False(store.Exists(WineKey));
        Assert.Null(store.Export(WineKey));
        File.WriteAllText(UserRegPath, UserReg);
        Assert.Null(store.Export(WineKey with { Key = "HKEY_CURRENT_USER/Software/Nobody" }));
    }

    [Fact]
    public async Task A_registry_save_is_backed_up_diffed_and_restored_with_a_safety_snapshot()
    {
        File.WriteAllText(UserRegPath, UserReg);
        var vault = new VaultSaveStore(Path.Combine(_root, "vault"));
        var game = new DetectedGame("Lanternfall", null, [], Registry: [WineKey]);

        var first = await vault.BackupAsync(game, SnapshotReason.Manual, Ct);
        Assert.Equal(1, first.Snapshot.Files);
        Assert.True((await vault.BackupAsync(game, SnapshotReason.Automatic, Ct)).Unchanged);

        File.WriteAllText(UserRegPath, UserReg.Replace("dword:00000007", "dword:00000063", StringComparison.Ordinal));
        var second = await vault.BackupAsync(game, SnapshotReason.Manual, Ct);
        var diff = await vault.DiffAsync(first.Snapshot.Id, second.Snapshot.Id, Ct);
        var change = Assert.Single(diff);
        Assert.Equal("HKEY_CURRENT_USER/Software/Mosslight Studio/Lanternfall (registry)", change.Path);

        var restore = await vault.RestoreAsync(game, first.Snapshot.Id, Ct);

        Assert.Contains("\"Level\"=dword:00000007", File.ReadAllText(UserRegPath), StringComparison.Ordinal);
        Assert.NotNull(restore.SafetySnapshot);
        Assert.Equal(1, restore.Written);
        await vault.RestoreAsync(game, restore.SafetySnapshot.Id, Ct);
        Assert.Contains("\"Level\"=dword:00000063", File.ReadAllText(UserRegPath), StringComparison.Ordinal);
    }

    [Fact]
    public void The_windows_registry_round_trips_a_key_tree()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The Windows registry exists only on Windows.");
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = @"Software\SaveVaultTests\" + Guid.NewGuid().ToString("N");
        var key = new RegistryLocation("HKEY_CURRENT_USER/" + path.Replace('\\', '/'), SaveKind.Save);
        var store = new PlatformRegistryStore();
        try
        {
            using (var created = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path))
            {
                created.SetValue("Slot", SlotBytes, Microsoft.Win32.RegistryValueKind.Binary);
                created.SetValue("Level", 7, Microsoft.Win32.RegistryValueKind.DWord);
                created.SetValue("Path", "%TEMP%\\x", Microsoft.Win32.RegistryValueKind.ExpandString);
                created.SetValue("Lines", Lines, Microsoft.Win32.RegistryValueKind.MultiString);
                created.SetValue("Big", 1L << 40, Microsoft.Win32.RegistryValueKind.QWord);
                using var sub = created.CreateSubKey("Options");
                sub.SetValue("", "default");
            }

            var export = store.Export(key)!;
            using (var changed = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path, writable: true)!)
            {
                changed.SetValue("Level", 99, Microsoft.Win32.RegistryValueKind.DWord);
                changed.CreateSubKey("Cheats")!.Dispose();
            }

            store.Import(key, export);

            Assert.Equal(export, store.Export(key));
            using var after = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path)!;
            Assert.Equal(7, after.GetValue("Level"));
            Assert.Equal(["Options"], after.GetSubKeyNames());
            Assert.Equal("%TEMP%\\x", after.GetValue("Path", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
