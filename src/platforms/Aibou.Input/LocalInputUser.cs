using Aibou.Platform;

namespace Aibou.Input;

/// <summary>Represents one stable local-player slot and its independent input manager.</summary>
public sealed class LocalInputUser
{
    private readonly LocalInputUserState _state;

    internal LocalInputUser(int index, InputDeviceId device, LocalInputUserState state, InputManager input)
    {
        Index = index;
        Device = device;
        _state = state;
        Input = input;
        IsConnected = true;
    }

    /// <summary>Gets this user's stable slot index.</summary>
    public int Index { get; }

    /// <summary>Gets the assigned platform device, or <see langword="null"/> when the user has left.</summary>
    public InputDeviceId? Device { get; internal set; }

    /// <summary>Gets whether the assigned device is connected; a new assignment is assumed connected until the next update polls it.</summary>
    public bool IsConnected { get; internal set; }

    /// <summary>Gets this user's independent action maps, contexts, and bindings.</summary>
    public IInputManager Input { get; }

    /// <summary>Gets a filtered view containing only this user's assigned device.</summary>
    public IInputState State => _state;

    internal LocalInputUserState FilteredState => _state;
}
