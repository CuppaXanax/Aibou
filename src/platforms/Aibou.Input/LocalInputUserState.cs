using System.Numerics;
using Aibou.Platform;

namespace Aibou.Input;

internal sealed class LocalInputUserState : IInputState
{
    private const GamepadButtons JoinButtons = GamepadButtons.Start | GamepadButtons.A;

    private IInputState? _source;
    private GamepadState[]? _gamepads;
    private InputDeviceId? _device;
    private bool _connected;
    private bool _consumeEnter;
    private bool _consumeSpace;
    private GamepadButtons _consumeGamepadButtons;

    public Vector2 MousePosition =>
        _device is { Kind: InputDeviceKind.KeyboardMouse } && _source is not null
            ? _source.MousePosition
            : Vector2.Zero;

    public Vector2 MouseDelta =>
        _device is { Kind: InputDeviceKind.KeyboardMouse } && _source is not null
            ? _source.MouseDelta
            : Vector2.Zero;

    public float ScrollWheelDelta =>
        _device is { Kind: InputDeviceKind.KeyboardMouse } && _source is not null
            ? _source.ScrollWheelDelta
            : 0f;

    public bool IsKeyDown(KeyCode key) =>
        _device is { Kind: InputDeviceKind.KeyboardMouse } &&
        !IsConsumedJoinKey(key) &&
        _source is not null &&
        _source.IsKeyDown(key);

    public bool WasKeyPressed(KeyCode key) =>
        _device is { Kind: InputDeviceKind.KeyboardMouse } &&
        !IsConsumedJoinKey(key) &&
        _source is not null &&
        _source.WasKeyPressed(key);

    public bool WasKeyReleased(KeyCode key) =>
        _device is { Kind: InputDeviceKind.KeyboardMouse } &&
        !IsConsumedJoinKey(key) &&
        _source is not null &&
        _source.WasKeyReleased(key);

    public bool IsMouseButtonDown(MouseButton button) =>
        _device is { Kind: InputDeviceKind.KeyboardMouse } &&
        _source is not null &&
        _source.IsMouseButtonDown(button);

    public bool WasMouseButtonPressed(MouseButton button) =>
        _device is { Kind: InputDeviceKind.KeyboardMouse } &&
        _source is not null &&
        _source.WasMouseButtonPressed(button);

    public bool WasMouseButtonReleased(MouseButton button) =>
        _device is { Kind: InputDeviceKind.KeyboardMouse } &&
        _source is not null &&
        _source.WasMouseButtonReleased(button);

    public GamepadState GetGamepad(int controllerIndex = 0)
    {
        if (_device is not { Kind: InputDeviceKind.Gamepad } device ||
            controllerIndex != 0 ||
            !_connected ||
            _gamepads is null)
        {
            return default;
        }

        GamepadState gamepad = _gamepads[device.Index];
        if (!gamepad.Connected)
        {
            return default;
        }

        GamepadButtons buttons = gamepad.Buttons & ~_consumeGamepadButtons;
        return new GamepadState(
            connected: true,
            gamepad.LeftStick,
            gamepad.RightStick,
            gamepad.LeftTrigger,
            gamepad.RightTrigger,
            buttons);
    }

    public void SetFrame(
        IInputState source,
        GamepadState[] gamepads,
        InputDeviceId? device,
        bool connected,
        bool consumeEnter,
        bool consumeSpace,
        GamepadButtons consumeGamepadButtons)
    {
        if (_device != device)
        {
            _consumeEnter = false;
            _consumeSpace = false;
            _consumeGamepadButtons = GamepadButtons.None;
        }

        _source = source;
        _gamepads = gamepads;
        _device = device;
        _connected = connected;

        if (device is { Kind: InputDeviceKind.KeyboardMouse })
        {
            if (_consumeEnter && !source.IsKeyDown(KeyCode.Enter))
            {
                _consumeEnter = false;
            }

            if (_consumeSpace && !source.IsKeyDown(KeyCode.Space))
            {
                _consumeSpace = false;
            }

            _consumeEnter |= consumeEnter;
            _consumeSpace |= consumeSpace;
        }
        else
        {
            _consumeEnter = false;
            _consumeSpace = false;
        }

        if (device is { Kind: InputDeviceKind.Gamepad } gamepadDevice)
        {
            GamepadState gamepad = gamepads[gamepadDevice.Index];
            GamepadButtons heldButtons = gamepad.Connected
                ? gamepad.Buttons
                : GamepadButtons.None;
            _consumeGamepadButtons &= heldButtons;
            _consumeGamepadButtons |= consumeGamepadButtons & JoinButtons;
        }
        else
        {
            _consumeGamepadButtons = GamepadButtons.None;
        }
    }

    private bool IsConsumedJoinKey(KeyCode key) =>
        (key == KeyCode.Enter && _consumeEnter) ||
        (key == KeyCode.Space && _consumeSpace);
}
