namespace Aibou.Input;

/// <summary>Configures local input-user capacity, joining, and per-user action setup.</summary>
public sealed class LocalInputUsersOptions
{
    /// <summary>Gets or sets the number of stable user slots, from 1 through 4.</summary>
    public int MaxUsers { get; set; } = 4;

    /// <summary>Gets or sets whether users join manually or by pressing a join button.</summary>
    public LocalJoinPolicy JoinPolicy { get; set; } = LocalJoinPolicy.PressToJoin;

    /// <summary>Gets or sets the callback run once for each newly created user action manager.</summary>
    public Action<InputManager>? ConfigureActions { get; set; }

    /// <summary>Gets or sets whether the shared keyboard and mouse can join automatically.</summary>
    public bool KeyboardCanJoin { get; set; } = true;
}
