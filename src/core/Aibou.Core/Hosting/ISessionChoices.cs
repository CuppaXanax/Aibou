namespace Aibou.Core.Hosting;

/// <summary>Exposes the choices a game is currently waiting on to <c>aibou choose</c> and <c>aibou advance --until-choice</c>.</summary>
/// <remarks>Both members are called on the host thread between frames. Register at most one per game.</remarks>
public interface ISessionChoices
{
    /// <summary>Gets the choices the player can make now, in display order, or an empty list when the game is not waiting.</summary>
    IReadOnlyList<SessionChoice> Current { get; }
    /// <summary>
    /// Selects one of <see cref="Current"/> by its zero-based index. The answered choices must be gone from
    /// <see cref="Current"/> when this returns, or <c>--until-choice</c> stops on them again.
    /// </summary>
    void Choose(int index);
}
