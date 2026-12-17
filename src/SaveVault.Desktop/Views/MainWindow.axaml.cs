using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using SaveVault.Desktop.ViewModels;

namespace SaveVault.Desktop.Views;

public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private WindowNotificationManager? _notifications;

    public MainWindow()
    {
        InitializeComponent();
        Opened += (_, _) => HideDrawnTitle();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == ExtendClientAreaToDecorationsHintProperty || e.Property == WindowStateProperty)
            {
                Dispatcher.UIThread.Post(HideDrawnTitle, DispatcherPriority.Loaded);
            }
        };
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

    /// <summary>The window is as narrow as the Steam Deck's screen (1280 px) or narrower: the Deck layout.</summary>
    public const double DeckWidth = 1280;

    /// <summary>The window is as narrow as a phone or a third of a wide screen: the phone layout (bottom tabs).</summary>
    public const double PhoneWidth = 720;

    public bool IsDeckLayout => Classes.Contains("deck");

    public bool IsPhoneLayout => Classes.Contains("phone");

    protected override void OnPropertyChanged(Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty || change.Property == WidthProperty
            || change.Property == DataContextProperty)
        {
            // A width set in code (tests, a saved size) counts at once; a resize by the user arrives as the client size.
            var width = change.Property == WidthProperty && !double.IsNaN(Width) ? Width
                : ClientSize.Width > 0 ? ClientSize.Width
                : Width;
            var phone = width <= PhoneWidth;
            Classes.Set("deck", !phone && width <= DeckWidth);
            Classes.Set("phone", phone);
            if (DataContext is MainWindowViewModel model)
            {
                model.IsPhone = phone;
            }
        }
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

    /// <summary>
    /// The top bar is the title bar and already shows the app's name, so the title the drawn window decorations put
    /// over it is hidden, and so is their full screen button, which would cover "Back up all". The decorations live
    /// above the window, out of reach of its styles.
    /// </summary>
    private void HideDrawnTitle()
    {
        if (this.GetVisualParent() is not { } host)
        {
            return;
        }

        foreach (var part in host.GetVisualDescendants().OfType<Control>())
        {
            switch (part.Name)
            {
                case "PART_TitleTextPanel" or "PART_FullScreenButton":
                    part.IsVisible = false;
                    break;
                case "PART_OverlayPanel" when part is Panel panel:
                    panel.Background = Avalonia.Media.Brushes.Transparent;
                    break;
            }
        }
    }
}
