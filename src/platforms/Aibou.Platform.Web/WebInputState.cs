using System.Numerics;

namespace Aibou.Platform.Web;

/// <summary>
/// Tracks double-buffered browser DOM keyboard, pointer, scroll wheel, and Gamepad API input events without per-frame managed allocations.
/// </summary>
public sealed class WebInputState : IInputState
{
    private readonly bool[] _currentKeys = new bool[256];
    private readonly bool[] _previousKeys = new bool[256];
    private readonly bool[] _mouseButtons = new bool[3];
    private readonly bool[] _previousMouseButtons = new bool[3];
    private readonly GamepadState[] _gamepads = new GamepadState[4];

    private Vector2 _mousePosition;
    private Vector2 _previousMousePosition;
    private Vector2 _rawMovementDelta;
    private Vector2 _mouseDelta;
    private float _scrollDelta;
    private bool _hasMousePos;
    private bool _isCursorCaptured;

    /// <summary>Gets the mouse position.</summary>
    public Vector2 MousePosition => _mousePosition;
    /// <summary>Gets the mouse delta.</summary>
    public Vector2 MouseDelta => _mouseDelta;
    /// <summary>Gets the scroll wheel delta.</summary>
    public float ScrollWheelDelta => _scrollDelta;

    /// <summary>Determines whether this instance is key down.</summary>
    public bool IsKeyDown(KeyCode key) => (ushort)key < 256 && _currentKeys[(ushort)key];
    /// <summary>Performs the was key pressed operation.</summary>
    public bool WasKeyPressed(KeyCode key) => (ushort)key < 256 && _currentKeys[(ushort)key] && !_previousKeys[(ushort)key];
    /// <summary>Performs the was key released operation.</summary>
    public bool WasKeyReleased(KeyCode key) => (ushort)key < 256 && !_currentKeys[(ushort)key] && _previousKeys[(ushort)key];
    /// <summary>Determines whether this instance is mouse button down.</summary>
    public bool IsMouseButtonDown(MouseButton button) => (byte)button < 3 && _mouseButtons[(byte)button];
    /// <summary>Performs the was mouse button pressed operation.</summary>
    public bool WasMouseButtonPressed(MouseButton button) => (byte)button < 3 && _mouseButtons[(byte)button] && !_previousMouseButtons[(byte)button];
    /// <summary>Performs the was mouse button released operation.</summary>
    public bool WasMouseButtonReleased(MouseButton button) => (byte)button < 3 && !_mouseButtons[(byte)button] && _previousMouseButtons[(byte)button];
    /// <summary>Gets the gamepad.</summary>
    public GamepadState GetGamepad(int controllerIndex = 0) => (uint)controllerIndex < 4u ? _gamepads[controllerIndex] : default;

    /// <summary>Performs the on dom key operation.</summary>
    public void OnDomKey(KeyCode key, bool down)
    {
        if ((ushort)key < 256) _currentKeys[(ushort)key] = down;
    }

    /// <summary>Performs the on dom pointer button operation.</summary>
    public void OnDomPointerButton(MouseButton button, bool down)
    {
        if ((byte)button < 3) _mouseButtons[(byte)button] = down;
    }

    /// <summary>Performs the on dom pointer move operation.</summary>
    public void OnDomPointerMove(float x, float y, float movementX = 0f, float movementY = 0f)
    {
        _mousePosition = new Vector2(x, y);
        if (!_hasMousePos)
        {
            _previousMousePosition = _mousePosition;
            _hasMousePos = true;
        }
        _rawMovementDelta.X += movementX;
        _rawMovementDelta.Y += movementY;
    }

    /// <summary>Performs the on dom wheel operation.</summary>
    public void OnDomWheel(float deltaY) => _scrollDelta += deltaY;

    /// <summary>Performs the on dom gamepad operation.</summary>
    public void OnDomGamepad(int index, in GamepadState state)
    {
        if ((uint)index < 4u) _gamepads[index] = state;
    }

    internal void SetCursorCaptured(bool captured)
    {
        _isCursorCaptured = captured;
        _rawMovementDelta = Vector2.Zero;
    }

    internal void ClearInputState()
    {
        Array.Clear(_currentKeys);
        Array.Clear(_previousKeys);
        Array.Clear(_mouseButtons);
        Array.Clear(_previousMouseButtons);
        _rawMovementDelta = Vector2.Zero;
        _mouseDelta = Vector2.Zero;
        _scrollDelta = 0f;
    }

    internal void AdvanceFrame()
    {
        Array.Copy(_currentKeys, _previousKeys, 256);
        Array.Copy(_mouseButtons, _previousMouseButtons, 3);
        if (_isCursorCaptured)
        {
            _mouseDelta = _rawMovementDelta;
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
        else
        {
            _mouseDelta = Vector2.Zero;
        }
        _rawMovementDelta = Vector2.Zero;
        _scrollDelta = 0f;
    }
}
