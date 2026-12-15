using System.Diagnostics;

namespace SaveVault.Infrastructure.Watcher;

/// <summary>A desktop notification from the background.</summary>
public interface INotifier
{
    void Notify(string title, string body);
}

public static class Notifiers
{
    /// <summary>
    /// Linux: <c>notify-send</c> when it is installed. Windows: none here; the app shows the watcher's activity, and
    /// in the tray (docs/watcher.md).
    /// </summary>
    public static INotifier ForCurrentOs() => OperatingSystem.IsLinux() ? new NotifySend() : new Silent();

    private sealed class Silent : INotifier
    {
        public void Notify(string title, string body)
        {
        }
    }

    private sealed class NotifySend : INotifier
    {
        public void Notify(string title, string body)
        {
            var start = new ProcessStartInfo("notify-send") { UseShellExecute = false };
            start.ArgumentList.Add("--app-name=SaveVault");
            start.ArgumentList.Add(title);
            start.ArgumentList.Add(body);
            try
            {
                using var process = Process.Start(start);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // notify-send is not installed.
            }
        }
    }
}
