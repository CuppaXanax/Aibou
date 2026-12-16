using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Platform.Windows;

/// <summary>
/// Tracks double-buffered Win32 keyboard/mouse events and polls XInput controllers without per-frame managed allocations.
/// </summary>
public sealed class WindowsInputState : IInputState
{
    private readonly bool[] _currentKeys = new bool[256];
    private readonly bool[] _previousKeys = new bool[256];
    private readonly bool[] _mouseButtons = new bool[3];
    private readonly bool[] _previousMouseButtons = new bool[3];
    private readonly GamepadState[] _gamepads = new GamepadState[4];

    private Vector2 _mousePosition;
    private Vector2 _previousMousePosition;
    private Vector2 _rawMouseDelta;
    private Vector2 _mouseDelta;
    private float _scrollDelta;
    private bool _hasMousePos;

    /// <summary>Gets the mouse position.</summary>
    public Vector2 MousePosition => _mousePosition;
    /// <summary>Gets the mouse delta.</summary>
    public Vector2 MouseDelta => _mouseDelta;
    /// <summary>Gets the scroll wheel delta.</summary>
    public float ScrollWheelDelta => _scrollDelta;

    /// <summary>Determines whether this instance is key down.</summary>
    public bool IsKeyDown(KeyCode key) => (ushort)key < 256 && _currentKeys[(ushort)key];
    /// <summary>Reports whether the key was pressed during the current input frame.</summary>
    public bool WasKeyPressed(KeyCode key) => (ushort)key < 256 && _currentKeys[(ushort)key] && !_previousKeys[(ushort)key];
    /// <summary>Reports whether the key was released during the current input frame.</summary>
    public bool WasKeyReleased(KeyCode key) => (ushort)key < 256 && !_currentKeys[(ushort)key] && _previousKeys[(ushort)key];
    /// <summary>Determines whether this instance is mouse button down.</summary>
    public bool IsMouseButtonDown(MouseButton button) => (byte)button < 3 && _mouseButtons[(byte)button];
    /// <summary>Reports whether the mouse button was pressed during the current input frame.</summary>
    public bool WasMouseButtonPressed(MouseButton button) => (byte)button < 3 && _mouseButtons[(byte)button] && !_previousMouseButtons[(byte)button];
    /// <summary>Reports whether the mouse button was released during the current input frame.</summary>
    public bool WasMouseButtonReleased(MouseButton button) => (byte)button < 3 && !_mouseButtons[(byte)button] && _previousMouseButtons[(byte)button];
    /// <summary>Gets the gamepad.</summary>
    public GamepadState GetGamepad(int controllerIndex = 0) => (uint)controllerIndex < 4u ? _gamepads[controllerIndex] : default;

    internal void BeginFrame()
    {
        Array.Copy(_currentKeys, _previousKeys, 256);
        Array.Copy(_mouseButtons, _previousMouseButtons, 3);
        _rawMouseDelta = Vector2.Zero;
        _mouseDelta = Vector2.Zero;
        _scrollDelta = 0f;
    }

    internal void EndEventPump(bool isCursorCaptured = false)
    {
        if (isCursorCaptured)
        {
            _mouseDelta = _rawMouseDelta;
            if (_hasMousePos)
            {
                _previousMousePosition = _mousePosition;
            }
        }
        else if (_hasMousePos)
        {
            _mouseDelta = _mousePosition - _previousMousePosition;
            _previousMousePosition = _mousePosition;
        }
        PollGamepads();
    }

    internal void ClearInputState()
    {
        Array.Clear(_currentKeys);
        Array.Clear(_previousKeys);
        Array.Clear(_mouseButtons);
        Array.Clear(_previousMouseButtons);
        _rawMouseDelta = Vector2.Zero;
        _mouseDelta = Vector2.Zero;
        _scrollDelta = 0f;
    }

    internal void OnKey(int vk, bool down)
    {
        if ((uint)vk < 256u)
        {
            _currentKeys[vk] = down;
        }
    }

    internal void OnMouseButton(MouseButton button, bool down)
    {
        if ((byte)button < 3)
        {
            _mouseButtons[(byte)button] = down;
        }
    }

    internal void OnMouseMove(int x, int y)
    {
        _mousePosition = new Vector2(x, y);
        if (!_hasMousePos)
        {
            _previousMousePosition = _mousePosition;
            _hasMousePos = true;
        }
    }

    internal void OnRawMouseDelta(int dx, int dy)
    {
        _rawMouseDelta.X += dx;
        _rawMouseDelta.Y += dy;
    }

    internal void OnMouseWheel(short delta)
    {
        _scrollDelta += delta / 120.0f;
    }

    private void PollGamepads()
    {
        for (uint i = 0; i < 4; i++)
        {
            uint res = XInputGetState(i, out XINPUT_STATE state);
            if (res == 0)
            {
                _gamepads[i] = new GamepadState(
                    connected: true,
                    leftStick: new Vector2(NormalizeThumb(state.Gamepad.sThumbLX, 7849), NormalizeThumb(state.Gamepad.sThumbLY, 7849)),
                    rightStick: new Vector2(NormalizeThumb(state.Gamepad.sThumbRX, 8689), NormalizeThumb(state.Gamepad.sThumbRY, 8689)),
                    leftTrigger: state.Gamepad.bLeftTrigger / 255.0f,
                    rightTrigger: state.Gamepad.bRightTrigger / 255.0f,
                    buttons: (GamepadButtons)state.Gamepad.wButtons);
            }
            else
            {
                _gamepads[i] = default;
            }
        }
    }

    private static float NormalizeThumb(short value, short deadzone)
    {
        if (value > deadzone)
        {
            return (value - deadzone) / (32767.0f - deadzone);
        }

        if (value < -deadzone)
        {
            return (value + deadzone) / (32768.0f - deadzone);
        }

        return 0f;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_GAMEPAD
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_STATE
    {
        public uint dwPacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint XInputGetState(uint dwUserIndex, out XINPUT_STATE pState);
}
