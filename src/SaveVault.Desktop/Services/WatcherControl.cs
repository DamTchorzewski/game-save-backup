using System.Diagnostics;

using SaveVault.Infrastructure.Platform;
using SaveVault.Infrastructure.Watcher;

namespace SaveVault.Desktop.Services;

/// <summary>The background watcher as the app sees it: its status file, starting and stopping it, autostart.</summary>
public interface IWatcherControl
{
    WatcherStatus? Status { get; }

    bool IsRunning { get; }

    /// <summary>The watcher's executable ships next to the app; a development build may not have it.</summary>
    bool IsInstalled { get; }

    bool Autostart { get; set; }

    void Refresh();

    void Launch();

    void Shutdown();
}

public sealed class WatcherControl(AppPaths paths, IAutostart autostart, TimeProvider time) : IWatcherControl
{
    private readonly WatcherStatusFile _file = new(paths.WatcherStatus);

    public WatcherStatus? Status { get; private set; }

    public bool IsRunning { get; private set; }

    public static string Executable => Path.Combine(AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "savevault-watcher.exe" : "savevault-watcher");

    public bool IsInstalled => File.Exists(Executable);

    public bool Autostart
    {
        get => autostart.IsEnabled;
        set
        {
            if (value)
            {
                autostart.Enable(Executable);
            }
            else
            {
                autostart.Disable();
            }
        }
    }

    public void Refresh()
    {
        Status = _file.Load();
        IsRunning = WatcherStatusFile.IsAlive(Status, time.GetUtcNow());
    }

    public void Launch()
    {
        if (!IsRunning && IsInstalled)
        {
            using var process = Process.Start(new ProcessStartInfo(Executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory,
            });
        }
    }

    public void Shutdown()
    {
        Refresh();
        if (IsRunning && Status is not null)
        {
            using var process = Process.GetProcessById(Status.ProcessId);
            process.Kill();
            process.WaitForExit(5000);
        }

        Refresh();
    }
}
