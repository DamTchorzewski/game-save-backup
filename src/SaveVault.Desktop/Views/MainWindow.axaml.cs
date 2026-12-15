using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Interactivity;
using Avalonia.Threading;

using SaveVault.Desktop.ViewModels;

namespace SaveVault.Desktop.Views;

public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private WindowNotificationManager? _notifications;

    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel model)
            {
                model.SearchRequested += () => SearchBox.Focus();
                model.Alert += (title, message) => _notifications?.Show(
                    new Notification(title, message, NotificationType.Warning, TimeSpan.FromSeconds(12)));
                _timer.Tick += async (_, _) => await model.TickAsync();
                _timer.Start();
                await model.TickAsync();
                await model.StartAsync();
            }
        };
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>When set, closing the window only hides it (the app stays in the tray).</summary>
    public Func<bool>? HideOnClose { get; set; }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _notifications = new WindowNotificationManager(this) { Position = NotificationPosition.BottomRight, MaxItems = 3 };
        LibraryButton.Focus();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!e.IsProgrammatic && HideOnClose?.Invoke() == true)
        {
            e.Cancel = true;
            Hide();
        }
    }
}
