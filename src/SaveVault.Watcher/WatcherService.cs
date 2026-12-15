using Microsoft.Extensions.Hosting;

using SaveVault.Infrastructure.Watcher;

namespace SaveVault.Watcher;

/// <summary>Runs the engine: one poll every few seconds until the host stops.</summary>
internal sealed class WatcherService(WatcherEngine engine, TimeProvider time) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await engine.StartAsync(stoppingToken).ConfigureAwait(false);
        engine.WriteStatus(time.GetUtcNow());
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(engine.PollInterval, time, stoppingToken).ConfigureAwait(false);
                await engine.TickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
