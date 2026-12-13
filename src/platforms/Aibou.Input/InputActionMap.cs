namespace Aibou.Input;

/// <summary>
/// Groups related input actions into a named context that can be pushed onto or popped from an <see cref="InputManager"/> stack.
/// </summary>
public sealed class InputActionMap
{
    private readonly InputManager _owner;
    private readonly int _mapIndex;
    private readonly List<InputActionId> _actionIds = new();

    internal InputActionMap(InputManager owner, int mapIndex, string name, bool consumeLowerContexts)
    {
        _owner = owner;
        _mapIndex = mapIndex;
        Name = name;
        ConsumeLowerContexts = consumeLowerContexts;
    }

    /// <summary>Gets the unique name of this action map context.</summary>
    public string Name { get; }

    /// <summary>
    /// Gets or sets a value indicating whether this context blocks evaluation of contexts lower on the active context stack.
    /// </summary>
    public bool ConsumeLowerContexts { get; set; }

    /// <summary>Gets the ordered list of action identifiers registered in this map.</summary>
    public IReadOnlyList<InputActionId> ActionIds => _actionIds;

    /// <summary>Registers a digital button action with optional default bindings.</summary>
    public InputActionId AddButton(string name, params ReadOnlySpan<InputBinding> bindings) =>
        Register(name, InputActionKind.Button, bindings);

    /// <summary>Registers a 1D analog axis action with optional default bindings.</summary>
    public InputActionId AddAxis1D(string name, params ReadOnlySpan<InputBinding> bindings) =>
        Register(name, InputActionKind.Axis1D, bindings);

    /// <summary>Registers a 2D directional or delta axis action with optional default bindings.</summary>
    public InputActionId AddAxis2D(string name, params ReadOnlySpan<InputBinding> bindings) =>
        Register(name, InputActionKind.Axis2D, bindings);

    private InputActionId Register(string name, InputActionKind kind, ReadOnlySpan<InputBinding> bindings)
    {
        InputActionId id = _owner.RegisterAction(_mapIndex, name, kind, bindings);
        _actionIds.Add(id);
        return id;
    }
}
