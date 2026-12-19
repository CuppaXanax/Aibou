namespace Aibou.Input;

/// <summary>Specifies whether local users join only by explicit calls or by pressing a join button.</summary>
public enum LocalJoinPolicy : byte
{
    /// <summary>Users are added only through <see cref="LocalInputUsers.Join(InputDeviceId)"/>.</summary>
    Manual = 0,

    /// <summary>Unassigned devices can join by pressing their configured join button.</summary>
    PressToJoin = 1
}
