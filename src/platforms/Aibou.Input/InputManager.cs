using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Aibou.Platform;

namespace Aibou.Input;

/// <summary>
/// Manages input action maps, context stacking, zero-allocation per-frame evaluation, runtime rebinding, and virtual action injection.
/// </summary>
public sealed class InputManager : IInputManager
{
    private const int InitialActionCapacity = 16;

    private readonly List<InputActionMap> _maps = new();
    private readonly Dictionary<string, int> _mapIndexByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, InputActionId> _actionIdByName = new(StringComparer.Ordinal);
    private readonly List<int> _contextStack = new();

    private ActionEntry[] _actions = new ActionEntry[InitialActionCapacity];
    private InputActionState[] _states = new InputActionState[InitialActionCapacity];
    private bool[] _mapEvaluated = new bool[8];
    private int _actionCount;

    /// <inheritdoc />
    public InputDeviceKind ActiveDeviceKind { get; private set; } = InputDeviceKind.None;

    /// <inheritdoc />
    public string? ActiveContextName =>
        _contextStack.Count > 0 ? _maps[_contextStack[^1]].Name : null;

    /// <summary>Gets the number of registered actions across all action maps.</summary>
    public int ActionCount => _actionCount;

    /// <inheritdoc />
    public InputActionMap CreateActionMap(string name, bool consumeLowerContexts = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_mapIndexByName.ContainsKey(name))
        {
            throw new ArgumentException($"An action map named '{name}' is already registered.", nameof(name));
        }

        int mapIndex = _maps.Count;
        var map = new InputActionMap(this, mapIndex, name, consumeLowerContexts);
        _maps.Add(map);
        _mapIndexByName.Add(name, mapIndex);

        if (_maps.Count > _mapEvaluated.Length)
        {
            Array.Resize(ref _mapEvaluated, _mapEvaluated.Length * 2);
        }

        return map;
    }

    /// <inheritdoc />
    public bool TryGetActionMap(string name, [NotNullWhen(true)] out InputActionMap? actionMap)
    {
        if (name is not null && _mapIndexByName.TryGetValue(name, out int mapIndex))
        {
            actionMap = _maps[mapIndex];
            return true;
        }

        actionMap = null;
        return false;
    }

    /// <inheritdoc />
    public void PushContext(string contextName)
    {
        int mapIndex = GetRequiredMapIndex(contextName);
        int existingIndex = _contextStack.IndexOf(mapIndex);
        if (existingIndex >= 0)
        {
            _contextStack.RemoveAt(existingIndex);
        }

        _contextStack.Add(mapIndex);
    }

    /// <inheritdoc />
    public bool PopContext()
    {
        if (_contextStack.Count == 0)
        {
            return false;
        }

        _contextStack.RemoveAt(_contextStack.Count - 1);
        return true;
    }

    /// <inheritdoc />
    public void SetContextActive(string contextName, bool active)
    {
        int mapIndex = GetRequiredMapIndex(contextName);
        int existingIndex = _contextStack.IndexOf(mapIndex);
        if (active)
        {
            if (existingIndex < 0)
            {
                _contextStack.Add(mapIndex);
            }
        }
        else if (existingIndex >= 0)
        {
            _contextStack.RemoveAt(existingIndex);
        }
    }

    /// <inheritdoc />
    public void Update(IInputState source, float deltaTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(source);

        float clampedDelta = deltaTimeSeconds > 0f ? deltaTimeSeconds : 0f;

        Array.Clear(_mapEvaluated, 0, _maps.Count);
        for (int i = _contextStack.Count - 1; i >= 0; i--)
        {
            int mapIndex = _contextStack[i];
            _mapEvaluated[mapIndex] = true;
            if (_maps[mapIndex].ConsumeLowerContexts)
            {
                break;
            }
        }

        InputDeviceKind frameDevice = InputDeviceKind.None;

        for (int i = 0; i < _actionCount; i++)
        {
            ref ActionEntry entry = ref _actions[i];
            InputActionState previous = _states[i];

            if (!_mapEvaluated[entry.MapIndex])
            {
                entry.HasInjection = false;
                _states[i] = new InputActionState(
                    IsDown: false,
                    WasPressed: false,
                    WasReleased: previous.IsDown,
                    Value: 0f,
                    Value2D: Vector2.Zero,
                    HoldDurationSeconds: 0f);
                continue;
            }

            bool isDown = false;
            float value1D = 0f;
            Vector2 value2D = Vector2.Zero;

            List<InputBinding> bindings = entry.CurrentBindings;
            for (int b = 0; b < bindings.Count; b++)
            {
                InputBinding binding = bindings[b];
                EvaluateBinding(source, in binding, ref isDown, ref value1D, ref value2D, ref frameDevice);
            }

            if (entry.HasInjection)
            {
                ApplyInjection(in entry, ref isDown, ref value1D, ref value2D, ref frameDevice);
                entry.HasInjection = false;
            }

            switch (entry.Kind)
            {
                case InputActionKind.Button:
                    value1D = isDown ? (value1D > 0f ? value1D : 1f) : 0f;
                    value2D = Vector2.Zero;
                    break;

                case InputActionKind.Axis1D:
                    isDown = isDown || MathF.Abs(value1D) > 0f;
                    value2D = Vector2.Zero;
                    break;

                case InputActionKind.Axis2D:
                    float length = value2D.Length();
                    value1D = length;
                    isDown = isDown || length > 0f;
                    break;
            }

            bool wasPressed = isDown && !previous.IsDown;
            bool wasReleased = !isDown && previous.IsDown;
            float holdDuration = isDown ? previous.HoldDurationSeconds + clampedDelta : 0f;

            _states[i] = new InputActionState(
                IsDown: isDown,
                WasPressed: wasPressed,
                WasReleased: wasReleased,
                Value: value1D,
                Value2D: value2D,
                HoldDurationSeconds: holdDuration);
        }

        if (frameDevice != InputDeviceKind.None)
        {
            ActiveDeviceKind = frameDevice;
        }
    }

    /// <inheritdoc />
    public InputActionState GetState(InputActionId actionId) =>
        (uint)actionId.Index < (uint)_actionCount ? _states[actionId.Index] : default;

    /// <inheritdoc />
    public bool IsDown(InputActionId actionId) =>
        (uint)actionId.Index < (uint)_actionCount && _states[actionId.Index].IsDown;

    /// <inheritdoc />
    public bool WasPressed(InputActionId actionId) =>
        (uint)actionId.Index < (uint)_actionCount && _states[actionId.Index].WasPressed;

    /// <inheritdoc />
    public bool WasReleased(InputActionId actionId) =>
        (uint)actionId.Index < (uint)_actionCount && _states[actionId.Index].WasReleased;

    /// <inheritdoc />
    public float GetAxis1D(InputActionId actionId) =>
        (uint)actionId.Index < (uint)_actionCount ? _states[actionId.Index].Value : 0f;

    /// <inheritdoc />
    public Vector2 GetAxis2D(InputActionId actionId) =>
        (uint)actionId.Index < (uint)_actionCount ? _states[actionId.Index].Value2D : Vector2.Zero;

    /// <inheritdoc />
    public bool TryGetActionId(string actionName, out InputActionId id)
    {
        if (actionName is not null && _actionIdByName.TryGetValue(actionName, out id))
        {
            return true;
        }

        id = InputActionId.Invalid;
        return false;
    }

    /// <inheritdoc />
    public IReadOnlyList<InputBinding> GetBindings(InputActionId actionId)
    {
        ValidateActionId(actionId);
        return _actions[actionId.Index].CurrentBindings;
    }

    /// <inheritdoc />
    public void Rebind(InputActionId actionId, int bindingIndex, InputBinding binding)
    {
        ValidateActionId(actionId);
        List<InputBinding> bindings = _actions[actionId.Index].CurrentBindings;
        if ((uint)bindingIndex >= (uint)bindings.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(bindingIndex));
        }

        bindings[bindingIndex] = binding;
    }

    /// <inheritdoc />
    public void AddBinding(InputActionId actionId, InputBinding binding)
    {
        ValidateActionId(actionId);
        _actions[actionId.Index].CurrentBindings.Add(binding);
    }

    /// <inheritdoc />
    public void ClearBindings(InputActionId actionId)
    {
        ValidateActionId(actionId);
        _actions[actionId.Index].CurrentBindings.Clear();
    }

    /// <inheritdoc />
    public void ResetBindingsToDefault()
    {
        for (int i = 0; i < _actionCount; i++)
        {
            List<InputBinding> current = _actions[i].CurrentBindings;
            List<InputBinding> defaults = _actions[i].DefaultBindings;
            current.Clear();
            for (int b = 0; b < defaults.Count; b++)
            {
                current.Add(defaults[b]);
            }
        }
    }

    /// <inheritdoc />
    public void InjectButton(InputActionId actionId, bool down)
    {
        ValidateActionId(actionId);
        ref ActionEntry entry = ref _actions[actionId.Index];
        entry.HasInjection = true;
        entry.InjectedDown = down;
        entry.InjectedAxis1D = down ? 1f : 0f;
        entry.InjectedAxis2D = Vector2.Zero;
    }

    /// <inheritdoc />
    public void InjectAxis1D(InputActionId actionId, float value)
    {
        ValidateActionId(actionId);
        ref ActionEntry entry = ref _actions[actionId.Index];
        entry.HasInjection = true;
        entry.InjectedDown = MathF.Abs(value) > 0f;
        entry.InjectedAxis1D = value;
        entry.InjectedAxis2D = Vector2.Zero;
    }

    /// <inheritdoc />
    public void InjectAxis2D(InputActionId actionId, Vector2 value)
    {
        ValidateActionId(actionId);
        ref ActionEntry entry = ref _actions[actionId.Index];
        entry.HasInjection = true;
        entry.InjectedDown = value.LengthSquared() > 0f;
        entry.InjectedAxis1D = value.Length();
        entry.InjectedAxis2D = value;
    }

    internal InputActionId RegisterAction(
        int mapIndex,
        string name,
        InputActionKind kind,
        ReadOnlySpan<InputBinding> bindings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_actionIdByName.ContainsKey(name))
        {
            throw new ArgumentException($"An action named '{name}' is already registered.", nameof(name));
        }

        if (_actionCount == _actions.Length)
        {
            int newCapacity = _actions.Length * 2;
            Array.Resize(ref _actions, newCapacity);
            Array.Resize(ref _states, newCapacity);
        }

        int index = _actionCount++;
        var defaultList = new List<InputBinding>(bindings.Length);
        var currentList = new List<InputBinding>(bindings.Length);
        for (int i = 0; i < bindings.Length; i++)
        {
            defaultList.Add(bindings[i]);
            currentList.Add(bindings[i]);
        }

        _actions[index] = new ActionEntry(name, kind, mapIndex, defaultList, currentList);
        _states[index] = default;

        var id = new InputActionId(index);
        _actionIdByName.Add(name, id);
        return id;
    }

    internal string GetActionName(int index) => _actions[index].Name;

    internal List<InputBinding> GetMutableBindings(int index) => _actions[index].CurrentBindings;

    private int GetRequiredMapIndex(string contextName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contextName);
        if (!_mapIndexByName.TryGetValue(contextName, out int mapIndex))
        {
            throw new KeyNotFoundException($"No action map named '{contextName}' is registered.");
        }

        return mapIndex;
    }

    private void ValidateActionId(InputActionId actionId)
    {
        if ((uint)actionId.Index >= (uint)_actionCount)
        {
            throw new ArgumentOutOfRangeException(nameof(actionId), "Action identifier does not reference a registered action.");
        }
    }

    private static void EvaluateBinding(
        IInputState source,
        in InputBinding binding,
        ref bool isDown,
        ref float value1D,
        ref Vector2 value2D,
        ref InputDeviceKind frameDevice)
    {
        switch (binding.Kind)
        {
            case InputBindingKind.Key:
            {
                bool modifierHeld = binding.ModifierKey == KeyCode.None || source.IsKeyDown(binding.ModifierKey);
                if (modifierHeld && binding.Key != KeyCode.None && source.IsKeyDown(binding.Key))
                {
                    isDown = true;
                    if (MathF.Abs(value1D) < 1f)
                    {
                        value1D = 1f;
                    }

                    frameDevice = InputDeviceKind.KeyboardMouse;
                }
                break;
            }

            case InputBindingKind.MouseButton:
            {
                if (source.IsMouseButtonDown(binding.MouseButton))
                {
                    isDown = true;
                    if (MathF.Abs(value1D) < 1f)
                    {
                        value1D = 1f;
                    }

                    frameDevice = InputDeviceKind.KeyboardMouse;
                }
                break;
            }

            case InputBindingKind.MouseDelta:
            {
                Vector2 delta = source.MouseDelta * binding.Scale;
                if (delta.LengthSquared() > 0f)
                {
                    value2D += delta;
                    if (MathF.Abs(delta.X) > MathF.Abs(value1D))
                    {
                        value1D = delta.X;
                    }

                    isDown = true;
                    frameDevice = InputDeviceKind.KeyboardMouse;
                }
                break;
            }

            case InputBindingKind.MouseScroll:
            {
                float scroll = source.ScrollWheelDelta * binding.Scale;
                if (scroll != 0f)
                {
                    value1D += scroll;
                    isDown = true;
                    frameDevice = InputDeviceKind.KeyboardMouse;
                }
                break;
            }

            case InputBindingKind.GamepadButton:
            {
                GamepadState gamepad = source.GetGamepad(binding.ControllerIndex);
                if (gamepad.Connected && binding.GamepadButton != GamepadButtons.None && gamepad.IsPressed(binding.GamepadButton))
                {
                    isDown = true;
                    if (MathF.Abs(value1D) < 1f)
                    {
                        value1D = 1f;
                    }

                    frameDevice = InputDeviceKind.Gamepad;
                }
                break;
            }

            case InputBindingKind.GamepadLeftStick:
            case InputBindingKind.GamepadRightStick:
            {
                GamepadState gamepad = source.GetGamepad(binding.ControllerIndex);
                if (gamepad.Connected)
                {
                    Vector2 raw = binding.Kind == InputBindingKind.GamepadLeftStick
                        ? gamepad.LeftStick
                        : gamepad.RightStick;
                    Vector2 filtered = ApplyRadialDeadzone(raw, binding.Deadzone);
                    if (filtered.LengthSquared() > 0f)
                    {
                        isDown = true;
                        if (filtered.LengthSquared() > value2D.LengthSquared())
                        {
                            value2D = filtered;
                        }

                        if (MathF.Abs(filtered.X) > MathF.Abs(value1D))
                        {
                            value1D = filtered.X;
                        }

                        frameDevice = InputDeviceKind.Gamepad;
                    }
                }
                break;
            }

            case InputBindingKind.GamepadLeftTrigger:
            case InputBindingKind.GamepadRightTrigger:
            {
                GamepadState gamepad = source.GetGamepad(binding.ControllerIndex);
                if (gamepad.Connected)
                {
                    float raw = binding.Kind == InputBindingKind.GamepadLeftTrigger
                        ? gamepad.LeftTrigger
                        : gamepad.RightTrigger;
                    float threshold = Math.Clamp(binding.Threshold, 0f, 0.9999f);
                    if (raw > threshold)
                    {
                        float rescaled = MathF.Min((raw - threshold) / (1f - threshold), 1f);
                        isDown = true;
                        if (MathF.Abs(rescaled) > MathF.Abs(value1D))
                        {
                            value1D = rescaled;
                        }

                        frameDevice = InputDeviceKind.Gamepad;
                    }
                }
                break;
            }

            case InputBindingKind.Composite1D:
            {
                bool neg = binding.NegativeKey != KeyCode.None && source.IsKeyDown(binding.NegativeKey);
                bool pos = binding.PositiveKey != KeyCode.None && source.IsKeyDown(binding.PositiveKey);
                if (neg || pos)
                {
                    frameDevice = InputDeviceKind.KeyboardMouse;
                }

                float axis = (pos ? 1f : 0f) - (neg ? 1f : 0f);
                if (axis != 0f)
                {
                    isDown = true;
                    if (MathF.Abs(axis) > MathF.Abs(value1D))
                    {
                        value1D = axis;
                    }
                }
                break;
            }

            case InputBindingKind.Composite2D:
            {
                bool up = binding.UpKey != KeyCode.None && source.IsKeyDown(binding.UpKey);
                bool down = binding.DownKey != KeyCode.None && source.IsKeyDown(binding.DownKey);
                bool left = binding.LeftKey != KeyCode.None && source.IsKeyDown(binding.LeftKey);
                bool right = binding.RightKey != KeyCode.None && source.IsKeyDown(binding.RightKey);

                if (up || down || left || right)
                {
                    frameDevice = InputDeviceKind.KeyboardMouse;
                }

                float x = (right ? 1f : 0f) - (left ? 1f : 0f);
                float y = (up ? 1f : 0f) - (down ? 1f : 0f);
                var vector = new Vector2(x, y);
                float lenSq = vector.LengthSquared();
                if (lenSq > 0f)
                {
                    if (binding.Normalize && lenSq > 1f)
                    {
                        vector /= MathF.Sqrt(lenSq);
                        lenSq = vector.LengthSquared();
                    }

                    isDown = true;
                    if (lenSq > value2D.LengthSquared())
                    {
                        value2D = vector;
                    }
                }
                break;
            }
        }
    }

    private static void ApplyInjection(
        in ActionEntry entry,
        ref bool isDown,
        ref float value1D,
        ref Vector2 value2D,
        ref InputDeviceKind frameDevice)
    {
        switch (entry.Kind)
        {
            case InputActionKind.Button:
                if (entry.InjectedDown)
                {
                    isDown = true;
                    value1D = 1f;
                    frameDevice = InputDeviceKind.Simulated;
                }
                break;

            case InputActionKind.Axis1D:
                if (MathF.Abs(entry.InjectedAxis1D) > 0f)
                {
                    if (MathF.Abs(entry.InjectedAxis1D) > MathF.Abs(value1D))
                    {
                        value1D = entry.InjectedAxis1D;
                    }

                    isDown = true;
                    frameDevice = InputDeviceKind.Simulated;
                }
                break;

            case InputActionKind.Axis2D:
                if (entry.InjectedAxis2D.LengthSquared() > 0f)
                {
                    if (entry.InjectedAxis2D.LengthSquared() > value2D.LengthSquared())
                    {
                        value2D = entry.InjectedAxis2D;
                    }

                    isDown = true;
                    frameDevice = InputDeviceKind.Simulated;
                }
                break;
        }
    }

    private static Vector2 ApplyRadialDeadzone(Vector2 raw, float deadzone)
    {
        float clampedDeadzone = Math.Clamp(deadzone, 0f, 0.9999f);
        float length = raw.Length();
        if (length <= clampedDeadzone)
        {
            return Vector2.Zero;
        }

        float rescaled = MathF.Min((length - clampedDeadzone) / (1f - clampedDeadzone), 1f);
        return (raw / length) * rescaled;
    }

    private struct ActionEntry(
        string name,
        InputActionKind kind,
        int mapIndex,
        List<InputBinding> defaultBindings,
        List<InputBinding> currentBindings)
    {
        public readonly string Name = name;
        public readonly InputActionKind Kind = kind;
        public readonly int MapIndex = mapIndex;
        public readonly List<InputBinding> DefaultBindings = defaultBindings;
        public readonly List<InputBinding> CurrentBindings = currentBindings;
        public bool HasInjection;
        public bool InjectedDown;
        public float InjectedAxis1D;
        public Vector2 InjectedAxis2D;
    }
}
