using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;

using Microsoft.Extensions.Logging;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Desktop.Controls;
using SaveVault.Desktop.Services;
using SaveVault.Desktop.ViewModels;
using SaveVault.Desktop.Views;
using SaveVault.Infrastructure.Art;
using SaveVault.Infrastructure.Cloud;
using SaveVault.Infrastructure.Games;
using SaveVault.Infrastructure.Games.Launchers;
using SaveVault.Infrastructure.Platform;
using SaveVault.Infrastructure.Saves;
using SaveVault.Infrastructure.Settings;
using SaveVault.Infrastructure.Watcher;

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
            var watcher = new WatcherControl(paths, Autostarts.ForCurrentUser(), TimeProvider.System);
            var settingsFile = new SettingsFile(paths.Settings);
            var cloud = new CloudControl(
                new CloudService(paths, http, TimeProvider.System, loggers.CreateLogger<CloudService>()), settingsFile,
                () => settingsFile.Load().VaultFolder ?? paths.DefaultVault, loggers.CreateLogger<CloudControl>());
            var steamGridDb = new SecretFile(paths.SteamGridDbKey);
            var art = new GameArtService(paths, LauncherLocations.ForCurrentUser(new WindowsRegistry()), http,
                () => new ArtSettings(settingsFile.Load().DownloadArt, steamGridDb.Load()), TimeProvider.System,
                loggers.CreateLogger<GameArtService>());
            var model = Compose(paths, scanner, new ContentDialogs(), watcher: watcher, cloud: cloud, art: art);
            var icon = Icon();
            var window = new MainWindow
            {
                DataContext = model,
                Icon = icon,
                HideOnClose = () => new SettingsFile(paths.Settings).Load().CloseToTray,
            };
            desktop.MainWindow = window;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            window.Closed += (_, _) => desktop.Shutdown();
            Tray(desktop, window, model, icon);
            var gamepad = Gamepads.Open() is { } reader ? new GamepadInput(window, reader) : null;
            desktop.Exit += (_, _) =>
            {
                http.Dispose();
                art.Dispose();
                gamepad?.Dispose();
                loggers.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// The composition root: the pages over a vault, the first run until it is finished. Tests call it with fakes.
    /// </summary>
    internal MainWindowViewModel Compose(AppPaths paths, IGameScanner scanner, IDialogs dialogs,
        TimeProvider? time = null, Func<string, ISaveStore>? openStore = null, IWatcherControl? watcher = null,
        ICloud? cloud = null, IGameArt? art = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var clock = time ?? TimeProvider.System;
        var file = new SettingsFile(paths.Settings);
        var saved = file.Load();
        var settings = new SettingsViewModel(paths, file, variant => RequestedThemeVariant = variant, watcher, cloud,
            dialogs, clock);
        VaultSaveStore? current = null;
        settings.Changed += changed =>
        {
            if (current is not null)
            {
                current.Guard = changed.ToGuardOptions();
            }
        };

        AppPages Pages(string vault)
        {
            var inner = openStore?.Invoke(vault) ?? new VaultSaveStore(vault, guard: file.Load().ToGuardOptions());
            current = inner as VaultSaveStore;
            ISaveStore store = cloud is null ? inner : new SyncingSaveStore(inner, cloud.RequestSync);
            var library = new LibraryViewModel(scanner, store, dialogs, clock) { Cloud = cloud, Art = art };
            return new AppPages(library, new StorageViewModel(store, dialogs), new GuardViewModel(store, watcher, clock),
                new SyncMatrixViewModel(library, store, cloud, clock), new TreePageViewModel(library));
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
            })
            {
                SaveDownloadArt = download =>
                {
                    file.Save(file.Load() with { DownloadArt = download });
                    settings.DownloadArt = download;
                },
            };

        return new MainWindowViewModel(settings, Pages, firstRun, saved.VaultFolder ?? paths.DefaultVault, watcher);
    }

    /// <summary>The tray icon: open, back up all, quit. Some Linux desktops have no tray; then there is none.</summary>
    private static void Tray(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window,
        MainWindowViewModel model, WindowIcon icon)
    {
        void Show()
        {
            window.Show();
            window.WindowState = WindowState.Normal;
            window.Activate();
        }

        var open = new NativeMenuItem("Open SaveVault");
        open.Click += (_, _) => Show();
        var backup = new NativeMenuItem("Back up all");
        backup.Click += async (_, _) =>
        {
            if (model.Library is { } library)
            {
                await library.BackupAllCommand.ExecuteAsync(null);
            }
        };
        var quit = new NativeMenuItem("Quit");
        quit.Click += (_, _) => desktop.Shutdown();

        var tray = new TrayIcon
        {
            Icon = icon,
            ToolTipText = "SaveVault",
            Menu = [open, backup, new NativeMenuItemSeparator(), quit],
        };
        tray.Clicked += (_, _) => Show();
        TrayIcon.SetIcons(Current!, [tray]);
    }

    /// <summary>The app icon, drawn from the logo geometry: a lime tile with the vault mark.</summary>
    private static WindowIcon Icon()
    {
        var tile = new Border
        {
            Width = 64,
            Height = 64,
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.Parse("#C6F432")),
            Child = new StrokeIcon
            {
                Data = (Geometry)Current!.FindResource("IconLogo")!,
                Width = 38,
                Height = 38,
                StrokeWidth = 2.2,
                Foreground = new SolidColorBrush(Color.Parse("#0B0F05")),
            },
        };
        tile.Measure(new Size(64, 64));
        tile.Arrange(new Rect(0, 0, 64, 64));
        using var bitmap = new RenderTargetBitmap(new PixelSize(64, 64));
        bitmap.Render(tile);
        var stream = new MemoryStream();
        bitmap.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        return new WindowIcon(stream);
    }
}
