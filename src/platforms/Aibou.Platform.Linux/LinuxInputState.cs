using System.Numerics;
using Aibou.Platform;

namespace Aibou.Platform.Linux;

/// <summary>
/// Tracks SDL3 keyboard, mouse, and up to four hot-plugged gamepads using allocation-free frame snapshots.
/// </summary>
public sealed unsafe class LinuxInputState : IInputState, IDisposable
{
    private const int GamepadCount = 4;
    private const int GamepadAxisLeftX = 0;
    private const int GamepadAxisLeftY = 1;
    private const int GamepadAxisRightX = 2;
    private const int GamepadAxisRightY = 3;
    private const int GamepadAxisLeftTrigger = 4;
    private const int GamepadAxisRightTrigger = 5;

    private readonly Sdl3Native? _sdl;
    private readonly bool _ownsNative;
    private readonly bool _initializedGamepadSubsystem;
    private readonly bool[] _currentKeys = new bool[256];
    private readonly bool[] _previousKeys = new bool[256];
    private readonly bool[] _mouseButtons = new bool[3];
    private readonly bool[] _previousMouseButtons = new bool[3];
    private readonly GamepadState[] _gamepads = new GamepadState[GamepadCount];
    private readonly nint[] _gamepadHandles = new nint[GamepadCount];
    private readonly int[] _gamepadIds = new int[GamepadCount];
    private Vector2 _mousePosition;
    private Vector2 _previousMousePosition;
    private Vector2 _rawMouseDelta;
    private Vector2 _mouseDelta;
    private float _scrollDelta;
    private bool _hasMousePosition;
    private bool _disposed;

    /// <summary>Gets the current mouse position in window coordinates.</summary>
    public Vector2 MousePosition => _mousePosition;

    /// <summary>Gets the mouse movement accumulated during the current frame.</summary>
    public Vector2 MouseDelta => _mouseDelta;

    /// <summary>Gets the current frame's vertical scroll-wheel delta.</summary>
    public float ScrollWheelDelta => _scrollDelta;

    /// <summary>Initializes a standalone input state, gracefully disabling native input if SDL3 is unavailable.</summary>
    public LinuxInputState() : this(Sdl3Native.TryLoad(), ownsNative: true)
    {
    }

    internal LinuxInputState(Sdl3Native? sdl, bool ownsNative = false)
    {
        _sdl = sdl;
        _ownsNative = ownsNative;
        _initializedGamepadSubsystem = sdl is not null && sdl.InitSubSystem(Sdl3Native.InitGamepad) != 0;
    }

    /// <inheritdoc />
    public bool IsKeyDown(KeyCode key) => (ushort)key < _currentKeys.Length && _currentKeys[(ushort)key];

    /// <inheritdoc />
    public bool WasKeyPressed(KeyCode key) => (ushort)key < _currentKeys.Length && _currentKeys[(ushort)key] && !_previousKeys[(ushort)key];

    /// <inheritdoc />
    public bool WasKeyReleased(KeyCode key) => (ushort)key < _currentKeys.Length && !_currentKeys[(ushort)key] && _previousKeys[(ushort)key];

    /// <inheritdoc />
    public bool IsMouseButtonDown(MouseButton button) => (byte)button < _mouseButtons.Length && _mouseButtons[(byte)button];

    /// <inheritdoc />
    public bool WasMouseButtonPressed(MouseButton button) => (byte)button < _mouseButtons.Length && _mouseButtons[(byte)button] && !_previousMouseButtons[(byte)button];

    /// <inheritdoc />
    public bool WasMouseButtonReleased(MouseButton button) => (byte)button < _mouseButtons.Length && !_mouseButtons[(byte)button] && _previousMouseButtons[(byte)button];

    /// <summary>Gets the snapshot for a connected SDL3 gamepad slot, or a disconnected default state.</summary>
    public GamepadState GetGamepad(int controllerIndex = 0) => (uint)controllerIndex < GamepadCount ? _gamepads[controllerIndex] : default;

    /// <summary>Maps an SDL scancode to the matching engine-independent key code.</summary>
    public static KeyCode MapScancode(int scancode) => scancode switch
    {
        >= 4 and <= 29 => (KeyCode)(0x41 + scancode - 4),
        >= 30 and <= 38 => (KeyCode)(0x31 + scancode - 30),
        39 => KeyCode.D0,
        40 => KeyCode.Enter,
        41 => KeyCode.Escape,
        42 => KeyCode.Backspace,
        43 => KeyCode.Tab,
        44 => KeyCode.Space,
        >= 58 and <= 69 => (KeyCode)(0x70 + scancode - 58),
        79 => KeyCode.Right,
        80 => KeyCode.Left,
        81 => KeyCode.Down,
        82 => KeyCode.Up,
        224 or 228 => KeyCode.Control,
        225 or 229 => KeyCode.Shift,
        226 or 230 => KeyCode.Alt,
        _ => KeyCode.None
    };

    /// <summary>Maps an SDL gamepad button index to the equivalent engine button flags.</summary>
    public static GamepadButtons MapGamepadButton(int button) => button switch
    {
        0 => GamepadButtons.A,
        1 => GamepadButtons.B,
        2 => GamepadButtons.X,
        3 => GamepadButtons.Y,
        4 => GamepadButtons.Back,
        6 => GamepadButtons.Start,
        7 => GamepadButtons.LeftThumb,
        8 => GamepadButtons.RightThumb,
        9 => GamepadButtons.LeftShoulder,
        10 => GamepadButtons.RightShoulder,
        11 => GamepadButtons.DPadUp,
        12 => GamepadButtons.DPadDown,
        13 => GamepadButtons.DPadLeft,
        14 => GamepadButtons.DPadRight,
        _ => GamepadButtons.None
    };

    /// <summary>Normalizes an SDL signed stick axis using the Windows backend's dead-zone convention.</summary>
    public static float NormalizeStickAxis(short value, bool invert = false, short deadzone = 7849)
    {
        float normalized = value > deadzone
            ? (value - deadzone) / (32767.0f - deadzone)
            : value < -deadzone
                ? (value + deadzone) / (32768.0f - deadzone)
                : 0.0f;
        return invert ? -normalized : normalized;
    }

    /// <summary>Requests low- and high-frequency rumble on a connected gamepad slot.</summary>
    public bool SetGamepadRumble(int slot, float lowFrequency, float highFrequency, uint durationMs)
    {
        if (_sdl is null || (uint)slot >= GamepadCount || _gamepadHandles[slot] == nint.Zero || _disposed)
        {
            return false;
        }

        ushort low = (ushort)(System.Math.Clamp(lowFrequency, 0.0f, 1.0f) * ushort.MaxValue);
        ushort high = (ushort)(System.Math.Clamp(highFrequency, 0.0f, 1.0f) * ushort.MaxValue);
        return _sdl.RumbleGamepad(_gamepadHandles[slot], low, high, durationMs) != 0;
    }

    internal void BeginFrame()
    {
        Array.Copy(_currentKeys, _previousKeys, _currentKeys.Length);
        Array.Copy(_mouseButtons, _previousMouseButtons, _mouseButtons.Length);
        _rawMouseDelta = Vector2.Zero;
        _mouseDelta = Vector2.Zero;
        _scrollDelta = 0.0f;
    }

    internal void EndEventPump(bool cursorCaptured)
    {
        if (cursorCaptured)
        {
            _mouseDelta = _rawMouseDelta;
        }
        else if (_hasMousePosition)
        {
            _mouseDelta = _mousePosition - _previousMousePosition;
        }

        _previousMousePosition = _mousePosition;
        PollGamepads();
    }

    internal void OnScancode(int scancode, bool down)
    {
        KeyCode key = MapScancode(scancode);
        if ((ushort)key < _currentKeys.Length)
        {
            _currentKeys[(ushort)key] = down;
        }
    }

    internal void OnMouseButton(MouseButton button, bool down)
    {
        if ((byte)button < _mouseButtons.Length)
        {
            _mouseButtons[(byte)button] = down;
        }
    }

    internal void OnMouseMove(float x, float y, float dx, float dy)
    {
        _mousePosition = new Vector2(x, y);
        _rawMouseDelta += new Vector2(dx, dy);
        _hasMousePosition = true;
    }

    internal void OnMouseWheel(float delta) => _scrollDelta += delta;

    internal void ClearInputState()
    {
        Array.Clear(_currentKeys);
        Array.Clear(_previousKeys);
        Array.Clear(_mouseButtons);
        Array.Clear(_previousMouseButtons);
        _rawMouseDelta = Vector2.Zero;
        _mouseDelta = Vector2.Zero;
        _scrollDelta = 0.0f;
        Array.Clear(_gamepads);
    }

    private void PollGamepads()
    {
        if (_sdl is null || _disposed)
        {
            return;
        }

        int count = 0;
        int* devices = _sdl.GetGamepads(&count);
        if (devices is not null)
        {
            for (int slot = 0; slot < GamepadCount; slot++)
            {
                if (_gamepadHandles[slot] == nint.Zero)
                {
                    continue;
                }

                bool stillConnected = false;
                for (int deviceIndex = 0; deviceIndex < count; deviceIndex++)
                {
                    if (devices[deviceIndex] == _gamepadIds[slot])
                    {
                        stillConnected = true;
                        break;
                    }
                }

                if (!stillConnected)
                {
                    _sdl.CloseGamepad(_gamepadHandles[slot]);
                    _gamepadHandles[slot] = nint.Zero;
                    _gamepadIds[slot] = 0;
                    _gamepads[slot] = default;
                }
            }

            for (int deviceIndex = 0; deviceIndex < count; deviceIndex++)
            {
                int id = devices[deviceIndex];
                int slot = FindGamepadSlot(id);
                if (slot < 0)
                {
                    slot = FindFreeGamepadSlot();
                    if (slot < 0)
                    {
                        continue;
                    }

                    nint handle = _sdl.OpenGamepad(id);
                    if (handle == nint.Zero)
                    {
                        continue;
                    }

                    _gamepadIds[slot] = id;
                    _gamepadHandles[slot] = handle;
                }

                _gamepads[slot] = ReadGamepad(_gamepadHandles[slot]);
            }

            _sdl.Free(devices);
        }
        else
        {
            for (int slot = 0; slot < GamepadCount; slot++)
            {
                if (_gamepadHandles[slot] != nint.Zero)
                {
                    _sdl.CloseGamepad(_gamepadHandles[slot]);
                    _gamepadHandles[slot] = nint.Zero;
                    _gamepadIds[slot] = 0;
                    _gamepads[slot] = default;
                }
            }
        }
    }

    private int FindGamepadSlot(int id)
    {
        for (int i = 0; i < GamepadCount; i++)
        {
            if (_gamepadHandles[i] != nint.Zero && _gamepadIds[i] == id)
            {
                return i;
            }
        }
        return -1;
    }

    private int FindFreeGamepadSlot()
    {
        for (int i = 0; i < GamepadCount; i++)
        {
            if (_gamepadHandles[i] == nint.Zero)
            {
                return i;
            }
        }
        return -1;
    }

    private GamepadState ReadGamepad(nint gamepad)
    {
        Vector2 left = new(
            NormalizeStickAxis(_sdl!.GetGamepadAxis(gamepad, GamepadAxisLeftX)),
            NormalizeStickAxis(_sdl.GetGamepadAxis(gamepad, GamepadAxisLeftY), invert: true));
        Vector2 right = new(
            NormalizeStickAxis(_sdl.GetGamepadAxis(gamepad, GamepadAxisRightX), deadzone: 8689),
            NormalizeStickAxis(_sdl.GetGamepadAxis(gamepad, GamepadAxisRightY), invert: true, deadzone: 8689));
        float leftTrigger = System.Math.Clamp(_sdl.GetGamepadAxis(gamepad, GamepadAxisLeftTrigger) / 32767.0f, 0.0f, 1.0f);
        float rightTrigger = System.Math.Clamp(_sdl.GetGamepadAxis(gamepad, GamepadAxisRightTrigger) / 32767.0f, 0.0f, 1.0f);
        GamepadButtons buttons = GamepadButtons.None;
        for (int button = 0; button <= 14; button++)
        {
            if (_sdl.GetGamepadButton(gamepad, button) != 0)
            {
                buttons |= MapGamepadButton(button);
            }
        }
        return new GamepadState(true, left, right, leftTrigger, rightTrigger, buttons);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        if (_sdl is not null)
        {
            for (int i = 0; i < GamepadCount; i++)
            {
                if (_gamepadHandles[i] != nint.Zero)
                {
                    _sdl.CloseGamepad(_gamepadHandles[i]);
                    _gamepadHandles[i] = nint.Zero;
                }
            }
            if (_initializedGamepadSubsystem)
            {
                _sdl.QuitSubSystem(Sdl3Native.InitGamepad);
            }
            if (_ownsNative)
            {
                _sdl.Dispose();
            }
        }
    }
}
