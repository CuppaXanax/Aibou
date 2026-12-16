using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Platform;

namespace Aibou.Input;

internal struct InputRecordingFrame
{
    private const int KeyCount = 256;
    private const int MouseButtonCount = 3;
    private const int GamepadCount = 4;

    [InlineArray(4)]
    private struct KeyBitSet
    {
        private ulong _element0;
    }

    [InlineArray(GamepadCount)]
    private struct GamepadSet
    {
        private GamepadState _element0;
    }

    private KeyBitSet _keyDown;
    private KeyBitSet _keyPressed;
    private KeyBitSet _keyReleased;
    private GamepadSet _gamepads;
    private uint _mouseBits;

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
            SetKey(ref frame._keyDown, i, source.IsKeyDown(key));
            SetKey(ref frame._keyPressed, i, source.WasKeyPressed(key));
            SetKey(ref frame._keyReleased, i, source.WasKeyReleased(key));
        }

        for (int i = 0; i < MouseButtonCount; i++)
        {
            var button = (MouseButton)i;
            SetMouse(ref frame._mouseBits, 0, i, source.IsMouseButtonDown(button));
            SetMouse(ref frame._mouseBits, 1, i, source.WasMouseButtonPressed(button));
            SetMouse(ref frame._mouseBits, 2, i, source.WasMouseButtonReleased(button));
        }

        for (int i = 0; i < GamepadCount; i++)
        {
            frame._gamepads[i] = source.GetGamepad(i);
        }

        return frame;
    }

    public bool IsKeyDown(KeyCode key) => (ushort)key < KeyCount && GetKey(ref _keyDown, (ushort)key);
    public bool WasKeyPressed(KeyCode key) => (ushort)key < KeyCount && GetKey(ref _keyPressed, (ushort)key);
    public bool WasKeyReleased(KeyCode key) => (ushort)key < KeyCount && GetKey(ref _keyReleased, (ushort)key);
    public bool IsMouseButtonDown(MouseButton button) => GetMouse(0, button);
    public bool WasMouseButtonPressed(MouseButton button) => GetMouse(1, button);
    public bool WasMouseButtonReleased(MouseButton button) => GetMouse(2, button);
    public GamepadState GetGamepad(int controllerIndex) => (uint)controllerIndex < GamepadCount ? _gamepads[controllerIndex] : default;

    private bool GetMouse(int group, MouseButton button)
    {
        int index = (byte)button;
        if (index >= MouseButtonCount)
        {
            return false;
        }

        return (_mouseBits & (1u << (group * MouseButtonCount + index))) != 0;
    }

    private static bool GetKey(ref KeyBitSet bits, int keyIndex) =>
        (bits[keyIndex >> 6] & (1UL << (keyIndex & 63))) != 0;

    private static void SetKey(ref KeyBitSet bits, int keyIndex, bool value)
    {
        ulong mask = 1UL << (keyIndex & 63);
        ref ulong word = ref bits[keyIndex >> 6];
        word = value ? word | mask : word & ~mask;
    }

    private static void SetMouse(ref uint bits, int group, int buttonIndex, bool value)
    {
        uint mask = 1u << (group * MouseButtonCount + buttonIndex);
        bits = value ? bits | mask : bits & ~mask;
    }
}
