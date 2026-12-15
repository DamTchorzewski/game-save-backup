using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

using Microsoft.Extensions.Logging;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Desktop.Services;
using SaveVault.Desktop.ViewModels;
using SaveVault.Desktop.Views;
using SaveVault.Infrastructure.Games;
using SaveVault.Infrastructure.Platform;
using SaveVault.Infrastructure.Saves;

using Serilog;
using Serilog.Extensions.Logging;

namespace SaveVault.Desktop;

public sealed partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = AppPaths.ForCurrentUser();
            var logger = new LoggerConfiguration()
                .WriteTo.File(Path.Combine(paths.Logs, "desktop-.log"), rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 7)
                .CreateLogger();
            var loggers = new SerilogLoggerFactory(logger, dispose: true);
            var http = GameScanner.CreateHttpClient();
            var scanner = GameScanner.Create(paths, http, loggers);
            desktop.MainWindow = new MainWindow { DataContext = Compose(paths, scanner, new ContentDialogs()) };
            desktop.Exit += (_, _) =>
            {
                http.Dispose();
                loggers.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// The composition root: the pages over a vault, the first run until it is finished. Tests call it with fakes.
    /// </summary>
    internal MainWindowViewModel Compose(AppPaths paths, IGameScanner scanner, IDialogs dialogs,
        TimeProvider? time = null, Func<string, ISaveStore>? openStore = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var clock = time ?? TimeProvider.System;
        var file = new SettingsFile(paths.Settings);
        var saved = file.Load();
        var settings = new SettingsViewModel(paths, file, variant => RequestedThemeVariant = variant);

        AppPages Pages(string vault)
        {
            var store = openStore?.Invoke(vault) ?? new VaultSaveStore(vault);
            return new AppPages(new LibraryViewModel(scanner, store, dialogs, clock), new StorageViewModel(store, dialogs));
        }

        Func<Action<string>, FirstRunViewModel>? firstRun = saved.FirstRunDone
            ? null
            : open => new FirstRunViewModel(scanner, paths.DefaultVault, folder =>
            {
                file.Save(file.Load() with
                {
                    VaultFolder = folder == paths.DefaultVault ? null : folder,
                    FirstRunDone = true,
                });
                open(folder);
            });

        return new MainWindowViewModel(settings, Pages, firstRun, saved.VaultFolder ?? paths.DefaultVault);
    }
}
