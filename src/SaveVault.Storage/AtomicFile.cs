namespace SaveVault.Storage;

/// <summary>
/// Writes a file so that it either does not exist or is complete: a temporary file in the same directory, flushed to
/// the disk, then renamed over the final name (an atomic rename on NTFS, ext4, btrfs).
/// </summary>
internal static class AtomicFile
{
    public const string TempPrefix = ".tmp-";

    public static void Write(string path, ReadOnlySpan<byte> bytes, FaultInjector faults, string kind)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, TempPrefix + Guid.NewGuid().ToString("N"));
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                       FileOptions.None))
            {
                stream.Write(bytes);
                faults.Hit($"{kind}:written");
                stream.Flush(flushToDisk: true);
            }

            faults.Hit($"{kind}:flushed");
            File.Move(temp, path, overwrite: true);
            faults.Hit($"{kind}:renamed");
        }
        catch (SimulatedCrashException)
        {
            // A crash leaves the temporary file behind, as a real one would.
            throw;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Removes temporary files left by an interrupted write.</summary>
    public static int CleanTemporaryFiles(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(directory, TempPrefix + "*", SearchOption.AllDirectories))
        {
            TryDelete(file);
            removed++;
        }

        return removed;
    }
}
