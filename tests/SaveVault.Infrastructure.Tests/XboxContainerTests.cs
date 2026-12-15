using System.Text;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Saves;

namespace SaveVault.Infrastructure.Tests;

/// <summary>Xbox app save containers (docs/xbox-saves.md), written here in the layout the Xbox app uses.</summary>
public sealed class XboxContainerTests : IDisposable
{
    private readonly string _root = PathText.Normalize(
        Path.Combine(Path.GetTempPath(), "savevault-xbox-tests", Guid.NewGuid().ToString("N")));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Wgs => PathText.Join(_root, "Packages", "Mosslight.Lanternfall_8wekyb3d8bbwe", "SystemAppData", "wgs");

    [Fact]
    public void The_index_and_container_lists_give_the_game_file_names()
    {
        var blobs = WriteContainers(("Slot 1", [("save.dat", "level 1"), ("thumb.png", "png")]), ("Settings", [("options", "vol=5")]));

        var files = XboxContainers.Read(Wgs);

        Assert.Equal(3, files.Count);
        var save = files.Single(f => f.Name == "save.dat");
        Assert.Equal("Slot 1/save.dat", save.ReadablePath);
        Assert.Equal(blobs["save.dat"], save.BlobPath);
        Assert.Equal("level 1", File.ReadAllText(Path.Combine(Wgs, save.BlobPath)));
    }

    [Fact]
    public void Extract_copies_the_files_out_under_their_own_names()
    {
        WriteContainers(("Slot 1", [("save.dat", "level 1")]), ("../Escape", [("con:x", "y")]));
        var target = Path.Combine(_root, "out");

        Assert.Equal(2, XboxContainers.Extract(Wgs, target));

        Assert.Equal("level 1", File.ReadAllText(Path.Combine(target, "Slot 1", "save.dat")));
        Assert.Equal("y", File.ReadAllText(Path.Combine(target, ".._Escape", "con_x")));
        Assert.False(Directory.Exists(Path.Combine(_root, "Escape")));
    }

    [Fact]
    public void A_damaged_index_is_skipped_not_thrown()
    {
        Directory.CreateDirectory(Path.Combine(Wgs, "0009_ABC"));
        File.WriteAllBytes(Path.Combine(Wgs, "0009_ABC", XboxContainers.IndexName), [1, 2, 3]);

        Assert.Empty(XboxContainers.Read(Wgs));
    }

    [Fact]
    public async Task A_diff_names_container_files_as_the_game_does()
    {
        var blobs = WriteContainers(("Slot 1", [("save.dat", "level 1")]));
        var store = new VaultSaveStore(Path.Combine(_root, "vault"));
        var game = new DetectedGame("Lanternfall", null, [new SaveLocation(Wgs, SaveKind.Save, IsDirectory: true)]);
        var first = await store.BackupAsync(game, SnapshotReason.Manual, Ct);
        File.WriteAllText(Path.Combine(Wgs, blobs["save.dat"]), "level 2");
        var second = await store.BackupAsync(game, SnapshotReason.Manual, Ct);

        var change = Assert.Single(await store.DiffAsync(first.Snapshot.Id, second.Snapshot.Id, Ct));

        Assert.Equal(PathText.Join(Wgs, "000900000ABCDEF0_0000000012345678", "Slot 1", "save.dat"), change.Path);
    }

    /// <summary>Writes one user's containers; returns each file's blob path relative to the wgs folder.</summary>
    private Dictionary<string, string> WriteContainers(params (string Name, (string File, string Content)[] Files)[] containers)
    {
        var user = "000900000ABCDEF0_0000000012345678";
        var folder = Path.Combine(Wgs, user);
        Directory.CreateDirectory(folder);
        var blobs = new Dictionary<string, string>(StringComparer.Ordinal);
        using var index = new MemoryStream();
        using (var writer = new BinaryWriter(index, Encoding.Unicode, leaveOpen: true))
        {
            writer.Write(14u);
            writer.Write(containers.Length);
            writer.Write(0u);
            WriteString(writer, "Mosslight.Lanternfall_8wekyb3d8bbwe!Game");
            writer.Write(DateTime.UtcNow.ToFileTimeUtc());
            writer.Write(0u);
            WriteString(writer, "{00000000-0000-0000-0000-000000000000}");
            writer.Write(0UL);
            foreach (var (name, files) in containers)
            {
                var guid = Guid.NewGuid();
                WriteString(writer, name);
                WriteString(writer, name);
                WriteString(writer, "\"0x8DC000000000000\"");
                writer.Write((byte)1);
                writer.Write(0u);
                writer.Write(guid.ToByteArray());
                writer.Write(DateTime.UtcNow.ToFileTimeUtc());
                writer.Write(new byte[16]);

                var containerFolder = Path.Combine(folder, guid.ToString("N").ToUpperInvariant());
                Directory.CreateDirectory(containerFolder);
                using var list = new MemoryStream();
                using (var listWriter = new BinaryWriter(list, Encoding.Unicode, leaveOpen: true))
                {
                    listWriter.Write(4u);
                    listWriter.Write(files.Length);
                    foreach (var (file, content) in files)
                    {
                        var blob = Guid.NewGuid();
                        var nameBytes = new byte[128];
                        Encoding.Unicode.GetBytes(file).CopyTo(nameBytes, 0);
                        listWriter.Write(nameBytes);
                        listWriter.Write(blob.ToByteArray());
                        listWriter.Write(blob.ToByteArray());
                        var blobName = blob.ToString("N").ToUpperInvariant();
                        File.WriteAllText(Path.Combine(containerFolder, blobName), content);
                        blobs[file] = $"{user}/{guid.ToString("N").ToUpperInvariant()}/{blobName}";
                    }
                }

                File.WriteAllBytes(Path.Combine(containerFolder, "container.1"), list.ToArray());
            }
        }

        File.WriteAllBytes(Path.Combine(folder, XboxContainers.IndexName), index.ToArray());
        return blobs;
    }

    private static void WriteString(BinaryWriter writer, string text)
    {
        writer.Write(text.Length);
        writer.Write(Encoding.Unicode.GetBytes(text));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
