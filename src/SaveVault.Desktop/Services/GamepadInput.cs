using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using SaveVault.Desktop.ViewModels;
using SaveVault.Infrastructure.Platform;

namespace SaveVault.Desktop.Services;

/// <summary>What a controller press does in the app (docs/controllers.md).</summary>
public enum GamepadAction
{
    Up,
    Down,
    Left,
    Right,

    /// <summary>A: press the focused control (Enter).</summary>
    Activate,

    /// <summary>B: close a dialog or go back (Escape).</summary>
    Back,

    /// <summary>X: back up the selected game.</summary>
    Backup,

    /// <summary>Y: search games.</summary>
    Search,

    /// <summary>LB / RB: the page before or after on the rail.</summary>
    PreviousPage,
    NextPage,
}

/// <summary>
/// Turns controller states into actions: a press acts once, and a held direction repeats after
/// <see cref="RepeatDelay"/> every <see cref="RepeatInterval"/>, like a held arrow key. Pure, so it is tested alone.
/// </summary>
public sealed class GamepadMapper
{
    public static readonly TimeSpan RepeatDelay = TimeSpan.FromMilliseconds(400);
    public static readonly TimeSpan RepeatInterval = TimeSpan.FromMilliseconds(110);

    private static readonly (GamepadButtons Button, GamepadAction Action, bool Repeats)[] Bindings =
    [
        (GamepadButtons.Up, GamepadAction.Up, true),
        (GamepadButtons.Down, GamepadAction.Down, true),
        (GamepadButtons.Left, GamepadAction.Left, true),
        (GamepadButtons.Right, GamepadAction.Right, true),
        (GamepadButtons.A, GamepadAction.Activate, false),
        (GamepadButtons.B, GamepadAction.Back, false),
        (GamepadButtons.X, GamepadAction.Backup, false),
        (GamepadButtons.Y, GamepadAction.Search, false),
        (GamepadButtons.LeftShoulder, GamepadAction.PreviousPage, false),
        (GamepadButtons.RightShoulder, GamepadAction.NextPage, false),
    ];

    private GamepadButtons _held;
    private TimeSpan _nextRepeat;

    public IReadOnlyList<GamepadAction> Step(GamepadButtons buttons, TimeSpan now)
    {
        var actions = new List<GamepadAction>();
        var pressed = buttons & ~_held;
        foreach (var (button, action, _) in Bindings)
        {
            if (pressed.HasFlag(button))
            {
                actions.Add(action);
            }
        }

        var directions = buttons & (GamepadButtons.Up | GamepadButtons.Down | GamepadButtons.Left | GamepadButtons.Right);
        if ((pressed & directions) != 0)
        {
            _nextRepeat = now + RepeatDelay;
        }
        else if (directions != 0 && now >= _nextRepeat)
        {
            foreach (var (button, action, repeats) in Bindings)
            {
                if (repeats && directions.HasFlag(button))
                {
                    actions.Add(action);
                }
            }

            _nextRepeat = now + RepeatInterval;
        }

        _held = buttons;
        return actions;
    }
}

/// <summary>
/// Polls the controller 60 times a second while the window is in front (never while a game is), and plays the
/// actions as the keys they stand for, so XY focus, lists and dialogs behave as with a keyboard.
/// </summary>
public sealed class GamepadInput : IDisposable
{
    private readonly Window _window;
    private readonly IGamepadReader _reader;
    private readonly GamepadMapper _mapper = new();
    private readonly DispatcherTimer _timer;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    public GamepadInput(Window window, IGamepadReader reader)
    {
        _window = window;
        _reader = reader;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input, (_, _) => Poll());
        _timer.Start();
    }

    private void Poll()
    {
        if (!_window.IsActive || !_window.IsVisible)
        {
            return;
        }

        foreach (var action in _mapper.Step(_reader.Read(), _clock.Elapsed))
        {
            Perform(_window, action);
        }
    }

    /// <summary>Does what an action stands for in the window.</summary>
    public static void Perform(Window window, GamepadAction action)
    {
        ArgumentNullException.ThrowIfNull(window);
        var model = window.DataContext as MainWindowViewModel;
        switch (action)
        {
            case GamepadAction.Up:
                Press(window, Key.Up);
                break;
            case GamepadAction.Down:
                Press(window, Key.Down);
                break;
            case GamepadAction.Left:
                Press(window, Key.Left);
                break;
            case GamepadAction.Right:
                Press(window, Key.Right);
                break;
            case GamepadAction.Activate:
                Press(window, Key.Enter);
                break;
            case GamepadAction.Back:
                Press(window, Key.Escape);
                break;
            case GamepadAction.Backup when model?.Library?.Selected?.BackupCommand is { } backup && backup.CanExecute(null):
                backup.Execute(null);
                break;
            case GamepadAction.Search when model is not null:
                model.FocusSearchCommand.Execute(null);
                break;
            case GamepadAction.PreviousPage or GamepadAction.NextPage when model is not null:
                model.CyclePage(action == GamepadAction.NextPage ? 1 : -1);
                break;
            default:
                break;
        }
    }

    private static void Press(Window window, Key key)
    {
        var target = window.FocusManager?.GetFocusedElement() as Interactive ?? window;
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = target });
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, Source = target });
    }

    public void Dispose()
    {
        _timer.Stop();
        _reader.Dispose();
    }
}
