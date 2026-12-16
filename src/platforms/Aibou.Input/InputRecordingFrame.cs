using System.Numerics;
using Aibou.Platform;

namespace Aibou.Input;

internal sealed class InputRecordingFrame
{
    private const int KeyCount = 256;
    private const int MouseButtonCount = 3;
    private const int GamepadCount = 4;

    private readonly bool[] _keyDown = new bool[KeyCount];
    private readonly bool[] _keyPressed = new bool[KeyCount];
    private readonly bool[] _keyReleased = new bool[KeyCount];
    private readonly bool[] _mouseDown = new bool[MouseButtonCount];
    private readonly bool[] _mousePressed = new bool[MouseButtonCount];
    private readonly bool[] _mouseReleased = new bool[MouseButtonCount];
    private readonly GamepadState[] _gamepads = new GamepadState[GamepadCount];

    public Vector2 MousePosition { get; private set; }
    public Vector2 MouseDelta { get; private set; }
    public float ScrollWheelDelta { get; private set; }

    public static InputRecordingFrame Capture(IInputState source)
    {
        var frame = new InputRecordingFrame
        {
            MousePosition = source.MousePosition,
            MouseDelta = source.MouseDelta,
            ScrollWheelDelta = source.ScrollWheelDelta
        };

        for (int i = 0; i < KeyCount; i++)
        {
            var key = (KeyCode)i;
            frame._keyDown[i] = source.IsKeyDown(key);
            frame._keyPressed[i] = source.WasKeyPressed(key);
            frame._keyReleased[i] = source.WasKeyReleased(key);
        }

        for (int i = 0; i < MouseButtonCount; i++)
        {
            var button = (MouseButton)i;
            frame._mouseDown[i] = source.IsMouseButtonDown(button);
            frame._mousePressed[i] = source.WasMouseButtonPressed(button);
            frame._mouseReleased[i] = source.WasMouseButtonReleased(button);
        }

        for (int i = 0; i < GamepadCount; i++)
            frame._gamepads[i] = source.GetGamepad(i);

        return frame;
    }

    public bool IsKeyDown(KeyCode key) => (ushort)key < KeyCount && _keyDown[(ushort)key];
    public bool WasKeyPressed(KeyCode key) => (ushort)key < KeyCount && _keyPressed[(ushort)key];
    public bool WasKeyReleased(KeyCode key) => (ushort)key < KeyCount && _keyReleased[(ushort)key];
    public bool IsMouseButtonDown(MouseButton button) => (byte)button < MouseButtonCount && _mouseDown[(byte)button];
    public bool WasMouseButtonPressed(MouseButton button) => (byte)button < MouseButtonCount && _mousePressed[(byte)button];
    public bool WasMouseButtonReleased(MouseButton button) => (byte)button < MouseButtonCount && _mouseReleased[(byte)button];
    public GamepadState GetGamepad(int controllerIndex) => (uint)controllerIndex < GamepadCount ? _gamepads[controllerIndex] : default;
}
