using System.Text;

namespace SaveVault.Infrastructure.Saves;

/// <summary>One file inside an Xbox app save container: the game's own name for it and the blob that holds it.</summary>
/// <param name="Container">The container's name, as the game named it.</param>
/// <param name="Name">The file's name inside the container.</param>
/// <param name="BlobPath">The blob's path relative to the folder that was read, with '/' separators.</param>
public sealed record XboxContainerFile(string Container, string Name, string BlobPath)
{
    /// <summary>The readable path: <c>container/name</c>.</summary>
    public string ReadablePath => Container + "/" + Name;
}

/// <summary>
/// The save containers of the Xbox app (docs/xbox-saves.md). A game's folder
/// <c>%LOCALAPPDATA%/Packages/&lt;package&gt;/SystemAppData/wgs/&lt;user&gt;_&lt;title&gt;/</c> holds
/// <c>containers.index</c>, which lists the containers, and one folder per container named after its GUID, which holds
/// <c>container.&lt;n&gt;</c> (the list of the container's files) and the files themselves as blobs named after GUIDs.
/// This reads those lists so the game's file names can be shown and the files copied out under them; the containers
/// themselves are backed up and restored as they are.
/// </summary>
public static class XboxContainers
{
    public const string IndexName = "containers.index";

    /// <summary>The files of every container index under a folder on disk.</summary>
    public static IReadOnlyList<XboxContainerFile> Read(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var files = Directory.EnumerateFiles(folder, IndexName, SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
            .ToList();
        return Read(files, relative =>
        {
            var full = Path.Combine(folder, relative);
            return File.Exists(full) ? File.ReadAllBytes(full) : null;
        });
    }

    /// <summary>
    /// The files of the container indexes among <paramref name="paths"/>, read through <paramref name="open"/> (a file
    /// on disk or in a snapshot). An index or a container list that cannot be parsed is skipped.
    /// </summary>
    public static IReadOnlyList<XboxContainerFile> Read(IEnumerable<string> paths, Func<string, byte[]?> open)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(open);
        var files = new List<XboxContainerFile>();
        foreach (var index in paths.Where(p => p == IndexName || p.EndsWith("/" + IndexName, StringComparison.Ordinal)))
        {
            var folder = index.Length == IndexName.Length ? "" : index[..^(IndexName.Length + 1)];
            try
            {
                var bytes = open(index);
                if (bytes is null)
                {
                    continue;
                }

                foreach (var container in ParseIndex(bytes))
                {
                    var containerFolder = Join(folder, container.Folder);
                    var list = open(Join(containerFolder, "container." + container.Number));
                    if (list is null)
                    {
                        continue;
                    }

                    files.AddRange(ParseContainer(list).Select(f =>
                        new XboxContainerFile(container.Name, f.Name, Join(containerFolder, f.Blob))));
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or ArgumentException)
            {
                // Not a format this reader knows; the files are still backed up as they are.
            }
        }

        return files;
    }

    /// <summary>Copies every container file out under its readable name; returns how many were copied.</summary>
    public static int Extract(string folder, string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var count = 0;
        foreach (var file in Read(folder))
        {
            var source = Path.Combine(folder, file.BlobPath);
            if (!File.Exists(source))
            {
                continue;
            }

            var destination = Storage.SafePath.Resolve(target, Clean(file.Container) + "/" + Clean(file.Name));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination, overwrite: true);
            count++;
        }

        return count;
    }

    internal sealed record ContainerEntry(string Name, int Number, string Folder);

    /// <summary>
    /// <c>containers.index</c>: version (u32), container count (u32), u32, the package name (string), a FILETIME,
    /// u32, an id (string), 8 bytes; then per container: its name, the name again, an id (three strings), its number
    /// (u8), u32, its folder GUID (16 bytes), a FILETIME and 16 bytes. Strings are a u32 length and UTF-16 characters.
    /// </summary>
    internal static IReadOnlyList<ContainerEntry> ParseIndex(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes), Encoding.Unicode);
        reader.ReadUInt32();
        var count = reader.ReadInt32();
        if (count is < 0 or > 100_000)
        {
            throw new InvalidDataException("The container index has an impossible container count.");
        }

        reader.ReadUInt32();
        ReadString(reader);
        reader.ReadUInt64();
        reader.ReadUInt32();
        ReadString(reader);
        reader.ReadUInt64();
        var containers = new List<ContainerEntry>(count);
        for (var i = 0; i < count; i++)
        {
            var name = ReadString(reader);
            ReadString(reader);
            ReadString(reader);
            var number = reader.ReadByte();
            reader.ReadUInt32();
            var folder = new Guid(reader.ReadBytes(16)).ToString("N").ToUpperInvariant();
            reader.ReadUInt64();
            reader.ReadBytes(16);
            containers.Add(new ContainerEntry(name, number, folder));
        }

        return containers;
    }

    /// <summary>
    /// <c>container.&lt;n&gt;</c>: version (u32), file count (u32), then per file its name (64 UTF-16 characters,
    /// NUL-padded) and its blob GUID twice (16 bytes each).
    /// </summary>
    internal static IReadOnlyList<(string Name, string Blob)> ParseContainer(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        reader.ReadUInt32();
        var count = reader.ReadInt32();
        if (count is < 0 || 8L + (count * 160L) > bytes.Length)
        {
            throw new InvalidDataException("The container list is shorter than its file count.");
        }

        var files = new List<(string, string)>(count);
        for (var i = 0; i < count; i++)
        {
            var name = Encoding.Unicode.GetString(reader.ReadBytes(128)).TrimEnd('\0');
            var cut = name.IndexOf('\0', StringComparison.Ordinal);
            name = cut >= 0 ? name[..cut] : name;
            var blob = new Guid(reader.ReadBytes(16)).ToString("N").ToUpperInvariant();
            reader.ReadBytes(16);
            files.Add((name, blob));
        }

        return files;
    }

    private static string ReadString(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        if (length is < 0 or > 4096)
        {
            throw new InvalidDataException("A string in the container index has an impossible length.");
        }

        return Encoding.Unicode.GetString(reader.ReadBytes(length * 2)).TrimEnd('\0');
    }

    private static string Join(string folder, string name) => folder.Length == 0 ? name : folder + "/" + name;

    /// <summary>A name made safe as one path segment.</summary>
    private static string Clean(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':']).ToHashSet();
        var clean = new string([.. name.Select(c => invalid.Contains(c) ? '_' : c)]).Trim().TrimEnd('.');
        return clean.Length == 0 || clean is "." or ".." ? "_" : clean;
    }
}
