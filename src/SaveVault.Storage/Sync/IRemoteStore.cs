namespace SaveVault.Storage.Sync;

/// <summary>A file in the cloud, by its path under the SaveVault folder there, with '/' separators.</summary>
public sealed record RemoteFile(string Path, long Size);

/// <summary>
/// Somewhere to keep the encrypted vault: a folder (a second disk, a NAS share) or an rclone remote. Paths are
/// relative to the SaveVault folder of that place.
/// </summary>
public interface IRemoteStore
{
    /// <summary>For people: "D:\Backups\SaveVault", "gdrive:SaveVault".</summary>
    string Name { get; }

    /// <summary>Every file, recursively. An empty list for a folder that does not exist yet.</summary>
    Task<IReadOnlyList<RemoteFile>> ListAsync(CancellationToken cancellationToken);

    /// <returns>The bytes, or null when there is no such file.</returns>
    Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>Writes the whole file; a reader never sees half of it where the place allows that.</summary>
    Task WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken);

    Task DeleteAsync(string path, CancellationToken cancellationToken);
}

/// <summary>A folder on this machine or a mounted share.</summary>
public sealed class FolderRemote(string root) : IRemoteStore
{
    public string Root { get; } = Path.GetFullPath(root);

    public string Name => Root;

    public Task<IReadOnlyList<RemoteFile>> ListAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(Root))
        {
            return Task.FromResult<IReadOnlyList<RemoteFile>>([]);
        }

        var files = new List<RemoteFile>();
        foreach (var path in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            if (!Path.GetFileName(path).StartsWith(AtomicFile.TempPrefix, StringComparison.Ordinal))
            {
                files.Add(new RemoteFile(Path.GetRelativePath(Root, path).Replace('\\', '/'), new FileInfo(path).Length));
            }
        }

        return Task.FromResult<IReadOnlyList<RemoteFile>>(files);
    }

    public async Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var full = Full(path);
        return File.Exists(full) ? await File.ReadAllBytesAsync(full, cancellationToken).ConfigureAwait(false) : null;
    }

    public Task WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        AtomicFile.Write(Full(path), bytes.Span, FaultInjector.None, "remote");
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string path, CancellationToken cancellationToken)
    {
        var full = Full(path);
        if (File.Exists(full))
        {
            File.Delete(full);
        }

        return Task.CompletedTask;
    }

    private string Full(string path) => SafePath.Resolve(Root, path);
}
