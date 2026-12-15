using System.Runtime.InteropServices;

namespace SaveVault.Infrastructure.Platform;

/// <summary>The controller buttons the app listens to, with the left stick folded into the D-pad.</summary>
[Flags]
public enum GamepadButtons
{
    None = 0,
    Up = 1 << 0,
    Down = 1 << 1,
    Left = 1 << 2,
    Right = 1 << 3,
    A = 1 << 4,
    B = 1 << 5,
    X = 1 << 6,
    Y = 1 << 7,
    LeftShoulder = 1 << 8,
    RightShoulder = 1 << 9,
    Back = 1 << 10,
    Start = 1 << 11,
}

/// <summary>Reads the first connected controller; <see cref="GamepadButtons.None"/> when there is none.</summary>
public interface IGamepadReader : IDisposable
{
    /// <summary>"SDL2", "XInput": where the buttons come from.</summary>
    string Name { get; }

    GamepadButtons Read();
}

/// <summary>
/// The controller layer (docs/controllers.md): SDL2's game controller API where the SDL2 library is installed (every
/// Steam Deck and most Linux desktops; SaveVault does not ship it), else XInput on Windows. Null: no controller support
/// on this system, and the app works with keyboard and mouse as before.
/// </summary>
public static class Gamepads
{
    /// <summary>A stick past this share of its range counts as a D-pad press.</summary>
    internal const double StickThreshold = 0.5;

    public static IGamepadReader? Open()
    {
        if (SdlGamepadReader.TryOpen() is { } sdl)
        {
            return sdl;
        }

        return OperatingSystem.IsWindows() ? new XInputGamepadReader() : null;
    }

    /// <summary>The D-pad direction a stick gives, Y pointing down.</summary>
    public static GamepadButtons Stick(short x, short y)
    {
        var limit = StickThreshold * short.MaxValue;
        var buttons = GamepadButtons.None;
        if (x <= -limit)
        {
            buttons |= GamepadButtons.Left;
        }
        else if (x >= limit)
        {
            buttons |= GamepadButtons.Right;
        }

        if (y <= -limit)
        {
            buttons |= GamepadButtons.Up;
        }
        else if (y >= limit)
        {
            buttons |= GamepadButtons.Down;
        }

        return buttons;
    }
}

/// <summary>SDL2's game controller API, loaded from the system's SDL2 library at run time.</summary>
internal sealed unsafe class SdlGamepadReader : IGamepadReader
{
    private const uint InitGameController = 0x2000;

    private static readonly string[] LibraryNames =
        OperatingSystem.IsWindows() ? ["SDL2.dll"]
        : OperatingSystem.IsMacOS() ? ["libSDL2-2.0.0.dylib", "libSDL2.dylib"]
        : ["libSDL2-2.0.so.0", "libSDL2-2.0.so", "libSDL2.so"];

    // SDL_GameControllerButton values for A, B, X, Y, Back, Start, shoulders and the D-pad.
    private static readonly (int Button, GamepadButtons Flag)[] Map =
    [
        (0, GamepadButtons.A), (1, GamepadButtons.B), (2, GamepadButtons.X), (3, GamepadButtons.Y),
        (4, GamepadButtons.Back), (6, GamepadButtons.Start), (9, GamepadButtons.LeftShoulder),
        (10, GamepadButtons.RightShoulder), (11, GamepadButtons.Up), (12, GamepadButtons.Down),
        (13, GamepadButtons.Left), (14, GamepadButtons.Right),
    ];

    private readonly nint _library;
    private readonly delegate* unmanaged[Cdecl]<int> _numJoysticks;
    private readonly delegate* unmanaged[Cdecl]<int, int> _isGameController;
    private readonly delegate* unmanaged[Cdecl]<int, nint> _open;
    private readonly delegate* unmanaged[Cdecl]<void> _update;
    private readonly delegate* unmanaged[Cdecl]<nint, int, byte> _button;
    private readonly delegate* unmanaged[Cdecl]<nint, int, short> _axis;
    private readonly delegate* unmanaged[Cdecl]<nint, int> _attached;
    private readonly delegate* unmanaged[Cdecl]<nint, void> _close;
    private readonly delegate* unmanaged[Cdecl]<uint, void> _quit;
    private nint _controller;
    private long _lastScan;

    private SdlGamepadReader(nint library)
    {
        _library = library;
        _numJoysticks = (delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(library, "SDL_NumJoysticks");
        _isGameController = (delegate* unmanaged[Cdecl]<int, int>)NativeLibrary.GetExport(library, "SDL_IsGameController");
        _open = (delegate* unmanaged[Cdecl]<int, nint>)NativeLibrary.GetExport(library, "SDL_GameControllerOpen");
        _update = (delegate* unmanaged[Cdecl]<void>)NativeLibrary.GetExport(library, "SDL_GameControllerUpdate");
        _button = (delegate* unmanaged[Cdecl]<nint, int, byte>)NativeLibrary.GetExport(library, "SDL_GameControllerGetButton");
        _axis = (delegate* unmanaged[Cdecl]<nint, int, short>)NativeLibrary.GetExport(library, "SDL_GameControllerGetAxis");
        _attached = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(library, "SDL_GameControllerGetAttached");
        _close = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(library, "SDL_GameControllerClose");
        _quit = (delegate* unmanaged[Cdecl]<uint, void>)NativeLibrary.GetExport(library, "SDL_QuitSubSystem");
    }

    public string Name => "SDL2";

    public static SdlGamepadReader? TryOpen()
    {
        foreach (var name in LibraryNames)
        {
            if (!NativeLibrary.TryLoad(name, typeof(SdlGamepadReader).Assembly, null, out var library))
            {
                continue;
            }

            try
            {
                var init = (delegate* unmanaged[Cdecl]<uint, int>)NativeLibrary.GetExport(library, "SDL_InitSubSystem");
                if (init(InitGameController) == 0)
                {
                    return new SdlGamepadReader(library);
                }
            }
            catch (EntryPointNotFoundException)
            {
            }

            NativeLibrary.Free(library);
        }

        return null;
    }

    public GamepadButtons Read()
    {
        _update();
        if (_controller != 0 && _attached(_controller) == 0)
        {
            _close(_controller);
            _controller = 0;
        }

        if (_controller == 0)
        {
            // Look for a newly connected controller once a second.
            var now = Environment.TickCount64;
            if (now - _lastScan < 1000)
            {
                return GamepadButtons.None;
            }

            _lastScan = now;
            var count = _numJoysticks();
            for (var i = 0; i < count && _controller == 0; i++)
            {
                if (_isGameController(i) != 0)
                {
                    _controller = _open(i);
                }
            }

            if (_controller == 0)
            {
                return GamepadButtons.None;
            }
        }

        var buttons = GamepadButtons.None;
        foreach (var (button, flag) in Map)
        {
            if (_button(_controller, button) != 0)
            {
                buttons |= flag;
            }
        }

        return buttons | Gamepads.Stick(_axis(_controller, 0), _axis(_controller, 1));
    }

    public void Dispose()
    {
        if (_controller != 0)
        {
            _close(_controller);
            _controller = 0;
        }

        _quit(InitGameController);
        NativeLibrary.Free(_library);
    }
}

/// <summary>XInput (built into Windows 8 and later): Xbox controllers and anything Steam Input presents as one.</summary>
internal sealed partial class XInputGamepadReader : IGamepadReader
{
    private const uint Connected = 0;

    private static readonly (ushort Mask, GamepadButtons Flag)[] Map =
    [
        (0x0001, GamepadButtons.Up), (0x0002, GamepadButtons.Down), (0x0004, GamepadButtons.Left),
        (0x0008, GamepadButtons.Right), (0x0010, GamepadButtons.Start), (0x0020, GamepadButtons.Back),
        (0x0100, GamepadButtons.LeftShoulder), (0x0200, GamepadButtons.RightShoulder), (0x1000, GamepadButtons.A),
        (0x2000, GamepadButtons.B), (0x4000, GamepadButtons.X), (0x8000, GamepadButtons.Y),
    ];

    private int _index = -1;
    private long _lastScan;
    private bool _unavailable;

    public string Name => "XInput";

    public GamepadButtons Read()
    {
        if (_unavailable)
        {
            return GamepadButtons.None;
        }

        try
        {
            if (_index < 0)
            {
                // Asking for a controller that is not there is slow; look for one once every two seconds.
                var now = Environment.TickCount64;
                if (now - _lastScan < 2000)
                {
                    return GamepadButtons.None;
                }

                _lastScan = now;
                for (var i = 0; i < 4 && _index < 0; i++)
                {
                    if (XInputGetState((uint)i, out _) == Connected)
                    {
                        _index = i;
                    }
                }

                if (_index < 0)
                {
                    return GamepadButtons.None;
                }
            }

            if (XInputGetState((uint)_index, out var state) != Connected)
            {
                _index = -1;
                return GamepadButtons.None;
            }

            var buttons = GamepadButtons.None;
            foreach (var (mask, flag) in Map)
            {
                if ((state.Buttons & mask) != 0)
                {
                    buttons |= flag;
                }
            }

            // XInput's Y axis points up.
            return buttons | Gamepads.Stick(state.ThumbLX, (short)Math.Clamp(-state.ThumbLY, short.MinValue, short.MaxValue));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _unavailable = true;
            return GamepadButtons.None;
        }
    }

    public void Dispose()
    {
    }

    [LibraryImport("xinput1_4.dll")]
    private static partial uint XInputGetState(uint userIndex, out XInputState state);

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }
}
