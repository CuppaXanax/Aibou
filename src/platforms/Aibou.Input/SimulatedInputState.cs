using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Platform;

namespace Aibou.Input;

/// <summary>
/// Provides a zero-allocation virtual <see cref="IInputState"/> implementation for automated tests, replays, and headless bots.
/// </summary>
public sealed class SimulatedInputState : IInputState, ISessionInput
{
    private readonly bool[] _currentKeys = new bool[256];
    private readonly bool[] _previousKeys = new bool[256];
    private readonly bool[] _currentMouseButtons = new bool[3];
    private readonly bool[] _previousMouseButtons = new bool[3];
    private readonly GamepadState[] _gamepads = new GamepadState[4];

    private Vector2 _mousePosition;
    private Vector2 _mouseDelta;
    private float _scrollDelta;

    /// <inheritdoc />
    public Vector2 MousePosition => _mousePosition;

    /// <inheritdoc />
    public Vector2 MouseDelta => _mouseDelta;

    /// <inheritdoc />
    public float ScrollWheelDelta => _scrollDelta;

    /// <inheritdoc />
    public bool IsKeyDown(KeyCode key) => (ushort)key < 256 && _currentKeys[(ushort)key];

    /// <inheritdoc />
    public bool WasKeyPressed(KeyCode key) =>
        (ushort)key < 256 && _currentKeys[(ushort)key] && !_previousKeys[(ushort)key];

    /// <inheritdoc />
    public bool WasKeyReleased(KeyCode key) =>
        (ushort)key < 256 && !_currentKeys[(ushort)key] && _previousKeys[(ushort)key];

    /// <inheritdoc />
    public bool IsMouseButtonDown(MouseButton button) =>
        (byte)button < 3 && _currentMouseButtons[(byte)button];

    /// <inheritdoc />
    public bool WasMouseButtonPressed(MouseButton button) =>
        (byte)button < 3 && _currentMouseButtons[(byte)button] && !_previousMouseButtons[(byte)button];

    /// <inheritdoc />
    public bool WasMouseButtonReleased(MouseButton button) =>
        (byte)button < 3 && !_currentMouseButtons[(byte)button] && _previousMouseButtons[(byte)button];

    /// <inheritdoc />
    public GamepadState GetGamepad(int controllerIndex = 0) =>
        (uint)controllerIndex < 4u ? _gamepads[controllerIndex] : default;

    /// <summary>Sets the pressed state of a keyboard key for the current frame.</summary>
    public void SetKey(KeyCode key, bool down)
    {
        if ((ushort)key < 256)
        {
            _currentKeys[(ushort)key] = down;
        }
    }

    /// <summary>Marks a keyboard key as pressed for the current frame.</summary>
    public void PressKey(KeyCode key) => SetKey(key, true);

    /// <summary>Marks a keyboard key as released for the current frame.</summary>
    public void ReleaseKey(KeyCode key) => SetKey(key, false);

    /// <summary>Sets the pressed state of a mouse button for the current frame.</summary>
    public void SetMouseButton(MouseButton button, bool down)
    {
        if ((byte)button < 3)
        {
            _currentMouseButtons[(byte)button] = down;
        }
    }

    /// <summary>Sets the current pointer position.</summary>
    public void SetMousePosition(Vector2 position) => _mousePosition = position;

    /// <summary>Sets the per-frame pointer movement delta.</summary>
    public void SetMouseDelta(Vector2 delta) => _mouseDelta = delta;

    /// <summary>Sets the per-frame scroll wheel delta.</summary>
    public void SetScrollDelta(float delta) => _scrollDelta = delta;

    /// <summary>Sets the controller snapshot for the specified zero-based controller index.</summary>
    public void SetGamepad(int controllerIndex, in GamepadState state)
    {
        if ((uint)controllerIndex < 4u)
        {
            _gamepads[controllerIndex] = state;
        }
    }

    /// <summary>
    /// Advances to the next simulated frame by copying current digital states to previous states and clearing per-frame deltas.
    /// </summary>
    public void NextFrame()
    {
        Array.Copy(_currentKeys, _previousKeys, 256);
        Array.Copy(_currentMouseButtons, _previousMouseButtons, 3);
        _mouseDelta = Vector2.Zero;
        _scrollDelta = 0f;
    }

    bool ISessionInput.IsSupported(string name) =>
        TryParseMouseButton(name, out _) || TryParseKey(name, out _);

    void ISessionInput.NextFrame(IReadOnlyList<string> held, Vector2? pointer)
    {
        NextFrame();
        Array.Clear(_currentKeys);
        Array.Clear(_currentMouseButtons);
        foreach (string name in held)
        {
            if (TryParseMouseButton(name, out MouseButton button))
            {
                SetMouseButton(button, true);
            }
            else if (TryParseKey(name, out KeyCode key))
            {
                SetKey(key, true);
            }
        }

        if (pointer is { } position)
        {
            _mouseDelta = position - _mousePosition;
            _mousePosition = position;
        }
    }

    // Enum.TryParse also accepts numbers and comma-separated lists, which are not key names.
    private static bool TryParseKey(string name, out KeyCode key) =>
        Enum.TryParse(name, ignoreCase: true, out key)
        && (ushort)key is > 0 and < 256
        && Enum.GetNames<KeyCode>().Contains(name, StringComparer.OrdinalIgnoreCase);

    private static bool TryParseMouseButton(string name, out MouseButton button)
    {
        foreach (MouseButton candidate in Enum.GetValues<MouseButton>())
        {
            if ((byte)candidate < 3 && string.Equals($"Mouse{candidate}", name, StringComparison.OrdinalIgnoreCase))
            {
                button = candidate;
                return true;
            }
        }
        button = default;
        return false;
    }

    /// <summary>Resets all simulated keyboard, mouse, and game controller states to their defaults.</summary>
    public void Clear()
    {
        Array.Clear(_currentKeys);
        Array.Clear(_previousKeys);
        Array.Clear(_currentMouseButtons);
        Array.Clear(_previousMouseButtons);
        Array.Clear(_gamepads);
        _mousePosition = Vector2.Zero;
        _mouseDelta = Vector2.Zero;
        _scrollDelta = 0f;
    }
}
