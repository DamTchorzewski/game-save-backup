using System.Diagnostics;
using System.Globalization;

using SaveVault.Storage;
using SaveVault.Storage.Chunking;

// Deduplication and throughput of the chunk store on synthetic save histories. Deterministic (fixed seeds), so the
// stored sizes are reproducible; the times depend on the machine. Output: a Markdown table for docs/benchmarks.md.
var root = Path.Combine(Path.GetTempPath(), "savevault-bench", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    Console.WriteLine("| Scenario | Versions | Data backed up | Stored | Ratio | Backup | Restore (last) |");
    Console.WriteLine("| -------- | -------: | -------------: | -----: | ----: | -----: | -------------: |");
    await Scenario.Run(root, "RPG campaign: one 2 MiB save, 3 small edits per session", 100, Scenario.Campaign);
    await Scenario.Run(root, "Open world: 40 MiB of incompressible saves, 1 % rewritten per session", 30, Scenario.OpenWorld);
    await Scenario.Run(root, "Many slots: 400 × 4 KiB files, 5 % of them change", 50, Scenario.ManySlots);
    await Scenario.Run(root, "Growing log: a text journal appended to each session", 60, Scenario.Journal);

    var data = new byte[256 * 1024 * 1024];
    new Random(1).NextBytes(data);
    var cdc = new FastCdc(ChunkerOptions.Default);
    var watch = Stopwatch.StartNew();
    var chunks = 0;
    var offset = 0;
    while (offset < data.Length)
    {
        offset += cdc.Cut(data.AsSpan(offset));
        chunks++;
    }

    watch.Stop();
    Console.WriteLine();
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"FastCDC alone: {data.Length / watch.Elapsed.TotalSeconds / (1024 * 1024):0} MiB/s, average chunk {data.Length / chunks / 1024.0:0.0} KiB"));
}
finally
{
    Directory.Delete(root, recursive: true);
}

internal static class Scenario
{
    public static async Task Run(string root, string name, int versions, Func<Random, int, Dictionary<string, byte[]>?, Dictionary<string, byte[]>> next)
    {
        var dir = Path.Combine(root, Guid.NewGuid().ToString("N"));
        var live = Path.Combine(dir, "live");
        var random = new Random(7);
        using var vault = Vault.Create(Path.Combine(dir, "vault"));
        Dictionary<string, byte[]>? files = null;
        long logical = 0;
        var backupTime = TimeSpan.Zero;
        ContentId last = default;
        for (var v = 0; v < versions; v++)
        {
            files = next(random, v, files);
            if (Directory.Exists(live))
            {
                Directory.Delete(live, recursive: true);
            }

            foreach (var (path, bytes) in files)
            {
                var full = Path.Combine(live, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await File.WriteAllBytesAsync(full, bytes);
            }

            var watch = Stopwatch.StartNew();
            var result = await vault.BackupAsync(new BackupRequest([new BackupSource("s", live)]));
            backupTime += watch.Elapsed;
            logical += result.Stats.BytesRead;
            last = result.Id;
        }

        var restoreWatch = Stopwatch.StartNew();
        await vault.RestoreAsync(last, [new RestoreTarget("s", Path.Combine(dir, "out"))]);
        restoreWatch.Stop();
        var stored = vault.GetStats().PackBytes;
        var lastSize = files!.Values.Sum(f => (long)f.Length);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"| {name} | {versions} | {Mib(logical)} | {Mib(stored)} | {(double)logical / stored:0.0}× | {logical / backupTime.TotalSeconds / (1024 * 1024):0} MiB/s | {lastSize / restoreWatch.Elapsed.TotalSeconds / (1024 * 1024):0} MiB/s |"));
    }

    private static string Mib(long bytes) => bytes < 1024 * 1024
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0} KiB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.0} MiB");

    public static Dictionary<string, byte[]> Campaign(Random random, int version, Dictionary<string, byte[]>? previous)
    {
        var save = previous?["campaign.sav"] ?? SaveLike(2 * 1024 * 1024, random);
        save = (byte[])save.Clone();
        for (var i = 0; i < 3; i++)
        {
            random.NextBytes(save.AsSpan(random.Next(save.Length - 64), 32));
        }

        return new() { ["campaign.sav"] = save };
    }

    public static Dictionary<string, byte[]> OpenWorld(Random random, int version, Dictionary<string, byte[]>? previous)
    {
        if (previous is null)
        {
            return Enumerable.Range(0, 4).ToDictionary(i => $"region{i}.dat", _ => RandomBytes(10 * 1024 * 1024, random));
        }

        var next = previous.ToDictionary(p => p.Key, p => (byte[])p.Value.Clone());
        foreach (var bytes in next.Values)
        {
            // 1 % of each file, in a few contiguous blocks.
            for (var block = 0; block < 4; block++)
            {
                random.NextBytes(bytes.AsSpan(random.Next(bytes.Length - 26_215), 26_214));
            }
        }

        return next;
    }

    public static Dictionary<string, byte[]> ManySlots(Random random, int version, Dictionary<string, byte[]>? previous)
    {
        var next = previous?.ToDictionary(p => p.Key, p => p.Value)
                   ?? Enumerable.Range(0, 400).ToDictionary(i => $"slots/slot{i:000}.sav", _ => SaveLike(4096, random));
        foreach (var key in next.Keys.Where(_ => random.NextDouble() < 0.05).ToList())
        {
            next[key] = SaveLike(4096, random);
        }

        return next;
    }

    public static Dictionary<string, byte[]> Journal(Random random, int version, Dictionary<string, byte[]>? previous)
    {
        var text = previous?["journal.txt"] ?? [];
        var entry = System.Text.Encoding.UTF8.GetBytes(
            $"Day {version}: travelled {random.Next(1, 50)} leagues, found {random.Next(0, 9)} relics.\n" + new string('.', random.Next(2000, 9000)) + "\n");
        return new() { ["journal.txt"] = [.. text, .. entry] };
    }

    private static byte[] RandomBytes(int length, Random random)
    {
        var bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }

    private static byte[] SaveLike(int length, Random random)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length;)
        {
            var size = Math.Min(length - i, random.Next(16, 256));
            var kind = random.Next(3);
            for (var j = 0; j < size; j++)
            {
                bytes[i + j] = kind switch { 0 => 0, 1 => (byte)random.Next(256), _ => (byte)('a' + ((i + j) % 26)) };
            }

            i += size;
        }

        return bytes;
    }
}
