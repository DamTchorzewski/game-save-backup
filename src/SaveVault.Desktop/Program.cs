using Avalonia;

using SaveVault.Infrastructure.Watcher;

using Velopack;

namespace SaveVault.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // The installer's hooks (docs/installation.md). They run before anything else, then exit. There is no update
        // check: SaveVault makes no network call the user did not set up (docs/privacy.md).
        var installer = VelopackApp.Build();
        if (OperatingSystem.IsWindows())
        {
            // An uninstalled app leaves no watcher starting with Windows. (The AppImage has no uninstaller.)
            installer.OnBeforeUninstallFastCallback(_ =>
            {
                Autostarts.ForCurrentUser().Disable();
                if (OperatingSystem.IsWindows())
                {
                    Infrastructure.Watcher.WindowsToast.Unregister();
                }
            });
        }

        installer.Run();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Used by the previewer and by the headless UI tests.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
