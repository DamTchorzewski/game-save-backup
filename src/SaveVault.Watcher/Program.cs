using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using SaveVault.Application.Games;
using SaveVault.Infrastructure.Cloud;
using SaveVault.Infrastructure.Games;
using SaveVault.Infrastructure.Platform;
using SaveVault.Infrastructure.Saves;
using SaveVault.Infrastructure.Watcher;

using Serilog;

namespace SaveVault.Watcher;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var paths = AppPaths.ForCurrentUser();
        if (args is ["--measure", var seconds])
        {
            return await MeasureAsync(paths, TimeSpan.FromSeconds(int.Parse(seconds, CultureInfo.InvariantCulture)))
                .ConfigureAwait(false);
        }

        // One watcher per user: the lock file stays open while it runs.
        Directory.CreateDirectory(paths.Data);
        FileStream lockFile;
        try
        {
            lockFile = new FileStream(paths.WatcherLock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            await Console.Error.WriteLineAsync("The SaveVault watcher is already running.").ConfigureAwait(false);
            return 0;
        }

        await using (lockFile.ConfigureAwait(false))
        {
            var builder = Host.CreateApplicationBuilder(args);
            builder.Services.AddSerilog(new LoggerConfiguration()
                .WriteTo.File(Path.Combine(paths.Logs, "watcher-.log"), rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 7)
                .CreateLogger(), dispose: true);
            builder.Services.AddSingleton(paths);
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton(_ => GameScanner.CreateHttpClient());
            builder.Services.AddSingleton(s => new CloudService(paths, s.GetRequiredService<HttpClient>(),
                TimeProvider.System, s.GetRequiredService<ILogger<CloudService>>()));
            builder.Services.AddSingleton(s => new WatcherEngine(paths,
                () => GameScanner.Create(paths, s.GetRequiredService<HttpClient>(), s.GetRequiredService<ILoggerFactory>()),
                (vault, guard) => new VaultSaveStore(vault, guard: guard), ProcessLists.ForCurrentOs(),
                Notifiers.ForCurrentOs(), TimeProvider.System, s.GetRequiredService<ILogger<WatcherEngine>>(),
                (vault, target, ct) => s.GetRequiredService<CloudService>().SyncAsync(vault, target, null, ct)));
            builder.Services.AddHostedService<WatcherService>();
            using var host = builder.Build();
            await host.RunAsync().ConfigureAwait(false);
            return 0;
        }
    }

    /// <summary>
    /// Polls like the watcher does, without backing up, and reports the CPU it cost (docs/benchmarks.md).
    /// </summary>
    private static async Task<int> MeasureAsync(AppPaths paths, TimeSpan duration)
    {
        ScanResult scan;
        using (var http = GameScanner.CreateHttpClient())
        {
            scan = await GameScanner.Create(paths, http, NullLoggerFactory.Instance)
                .RunAsync(new ScanOptions(IncludeUninstalled: false), CancellationToken.None).ConfigureAwait(false);
        }

        // As in the watcher: the manifest is dropped after a scan.
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        var matcher = new SaveVault.Application.Watcher.GameMatcher(scan.Games);
        var list = ProcessLists.ForCurrentOs();
        var interval = SaveVault.Application.Watcher.WatcherOptions.Default.PollInterval;

        using var self = Process.GetCurrentProcess();
        var cpuBefore = self.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        var polls = 0;
        var processes = 0;
        var slowest = TimeSpan.Zero;
        while (clock.Elapsed < duration)
        {
            var poll = Stopwatch.StartNew();
            var current = list.Current();
            matcher.Match(current);
            slowest = poll.Elapsed > slowest ? poll.Elapsed : slowest;
            processes = current.Count;
            polls++;
            await Task.Delay(interval).ConfigureAwait(false);
        }

        self.Refresh();
        var cpu = self.TotalProcessorTime - cpuBefore;
        var share = cpu.TotalMilliseconds / clock.Elapsed.TotalMilliseconds / Environment.ProcessorCount;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"games watched {matcher.Count}, processes {processes}, polls {polls} every {interval.TotalSeconds} s"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"cpu {cpu.TotalMilliseconds:0} ms in {clock.Elapsed.TotalSeconds:0} s = {share:P3} of the machine, {cpu.TotalMilliseconds / polls:0.0} ms per poll, slowest poll {slowest.TotalMilliseconds:0.0} ms"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"working set {self.WorkingSet64 / 1024 / 1024} MB, private {self.PrivateMemorySize64 / 1024 / 1024} MB, live managed {GC.GetTotalMemory(forceFullCollection: true) / 1024 / 1024} MB, {Environment.ProcessorCount} logical cores"));
        return 0;
    }
}
