using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Aibou.Platform;

namespace Aibou.Input;

/// <summary>
/// Provides platform-neutral, allocation-free action evaluation, context stacking, runtime rebinding, and virtual input injection.
/// </summary>
public interface IInputManager
{
    /// <summary>Gets the device class that most recently drove an active input action.</summary>
    InputDeviceKind ActiveDeviceKind { get; }

    /// <summary>Gets the name of the topmost active context on the context stack, or <see langword="null"/> if none is active.</summary>
    string? ActiveContextName { get; }

    /// <summary>Creates and registers a named <see cref="InputActionMap"/> context.</summary>
    InputActionMap CreateActionMap(string name, bool consumeLowerContexts = false);

    /// <summary>Attempts to retrieve a registered <see cref="InputActionMap"/> by name.</summary>
    bool TryGetActionMap(string name, [NotNullWhen(true)] out InputActionMap? actionMap);

    /// <summary>Pushes a registered context onto the top of the active context stack.</summary>
    void PushContext(string contextName);

    /// <summary>Pops the topmost context from the active context stack.</summary>
    bool PopContext();

    /// <summary>Activates or deactivates a registered context on the active context stack.</summary>
    void SetContextActive(string contextName, bool active);

    /// <summary>Evaluates all active contexts against <paramref name="source"/> for the current frame.</summary>
    void Update(IInputState source, float deltaTimeSeconds);

    /// <summary>Gets the full evaluated state of the specified action.</summary>
    InputActionState GetState(InputActionId actionId);

    /// <summary>Returns whether the specified action is currently down.</summary>
    bool IsDown(InputActionId actionId);

    /// <summary>Returns whether the specified action transitioned to down on the current frame.</summary>
    bool WasPressed(InputActionId actionId);

    /// <summary>Returns whether the specified action transitioned to up on the current frame.</summary>
    bool WasReleased(InputActionId actionId);

    /// <summary>Gets the scalar 1D value of the specified action.</summary>
    float GetAxis1D(InputActionId actionId);

    /// <summary>Gets the 2D vector value of the specified action.</summary>
    Vector2 GetAxis2D(InputActionId actionId);

    /// <summary>Attempts to resolve a registered action identifier by its unique action name.</summary>
    bool TryGetActionId(string actionName, out InputActionId id);

    /// <summary>Gets the active bindings currently assigned to the specified action.</summary>
    IReadOnlyList<InputBinding> GetBindings(InputActionId actionId);

    /// <summary>Replaces the binding at <paramref name="bindingIndex"/> for the specified action.</summary>
    void Rebind(InputActionId actionId, int bindingIndex, InputBinding binding);

    /// <summary>Appends a new binding to the specified action.</summary>
    void AddBinding(InputActionId actionId, InputBinding binding);

    /// <summary>Removes all current bindings from the specified action.</summary>
    void ClearBindings(InputActionId actionId);

    /// <summary>Restores every registered action to its originally registered default bindings.</summary>
    void ResetBindingsToDefault();

    /// <summary>Injects a single-frame virtual button state for testing or automation.</summary>
    void InjectButton(InputActionId actionId, bool down);

    /// <summary>Injects a single-frame virtual 1D axis value for testing or automation.</summary>
    void InjectAxis1D(InputActionId actionId, float value);

    /// <summary>Injects a single-frame virtual 2D axis vector for testing or automation.</summary>
    void InjectAxis2D(InputActionId actionId, Vector2 value);
}
