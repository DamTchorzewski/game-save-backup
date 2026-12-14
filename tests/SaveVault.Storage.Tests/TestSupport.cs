using SaveVault.Storage.Chunking;

namespace SaveVault.Storage.Tests;

/// <summary>A temporary directory deleted after the test.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir() => Directory.CreateDirectory(Path);

    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "savevault-tests", Guid.NewGuid().ToString("N"));

    public string Sub(string name)
    {
        var path = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>A folder's files as relative path → bytes; written, read and compared by tests.</summary>
internal static class FileTree
{
    public static void Write(string directory, IReadOnlyDictionary<string, byte[]> files)
    {
        foreach (var (relative, bytes) in files)
        {
            var path = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
    }

    public static Dictionary<string, byte[]> Read(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .ToDictionary(
                p => Path.GetRelativePath(directory, p).Replace(Path.DirectorySeparatorChar, '/'),
                File.ReadAllBytes,
                StringComparer.Ordinal);
    }

    public static void Replace(string directory, IReadOnlyDictionary<string, byte[]> files)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        Directory.CreateDirectory(directory);
        Write(directory, files);
    }

    public static void AssertEqual(IReadOnlyDictionary<string, byte[]> expected, IReadOnlyDictionary<string, byte[]> actual)
    {
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), actual.Keys.Order(StringComparer.Ordinal));
        foreach (var (path, bytes) in expected)
        {
            Assert.True(bytes.AsSpan().SequenceEqual(actual[path]), $"{path} differs");
        }
    }

    public static bool AreEqual(IReadOnlyDictionary<string, byte[]> expected, IReadOnlyDictionary<string, byte[]> actual) =>
        expected.Count == actual.Count
        && expected.All(e => actual.TryGetValue(e.Key, out var a) && e.Value.AsSpan().SequenceEqual(a));
}

/// <summary>Deterministic test data: random bytes, and "save-like" bytes (structured, partly repetitive).</summary>
internal static class Data
{
    public static byte[] Random(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    /// <summary>A save-like file: records with counters and names, some zero padding; compresses like real saves.</summary>
    public static byte[] SaveLike(int length, int seed)
    {
        var random = new Random(seed);
        var bytes = new byte[length];
        var i = 0;
        while (i < length)
        {
            var record = random.Next(4);
            var size = Math.Min(length - i, random.Next(16, 256));
            if (record == 0)
            {
                i += size; // zero padding
                continue;
            }

            for (var j = 0; j < size; j++)
            {
                bytes[i + j] = record == 1 ? (byte)random.Next(256) : (byte)('a' + ((i + j) % 26));
            }

            i += size;
        }

        return bytes;
    }

    public static VaultOptions Options(FaultInjector? faults = null, ChunkerOptions? chunker = null) => new()
    {
        Host = "test-host",
        Faults = faults ?? FaultInjector.None,
        Chunker = chunker ?? new ChunkerOptions(256, 1024, 8192),
        LockTimeout = TimeSpan.FromSeconds(2),
    };
}
