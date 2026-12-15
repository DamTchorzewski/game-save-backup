using Avalonia.Threading;

namespace SaveVault.Desktop.Tests;

internal static class Ui
{
    /// <summary>Runs the dispatcher until <paramref name="condition"/> holds (the store works on the thread pool).</summary>
    public static async Task Until(Func<bool> condition, int timeoutMs = 15_000)
    {
        var started = Environment.TickCount64;
        while (!condition())
        {
            if (Environment.TickCount64 - started > timeoutMs)
            {
                throw new TimeoutException("The UI did not reach the expected state in time.");
            }

            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The repository root, found from the test's output folder.</summary>
    public static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SaveVault.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new DirectoryNotFoundException("SaveVault.slnx not found.");
    }
}
