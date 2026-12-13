namespace Aibou.Networking;

/// <summary>
/// Evaluates per-connection object relevancy according to <see cref="NetInterestPolicy"/>, spatial proximity, ownership, team masks, and hysteresis.
/// </summary>
public interface INetInterestFilter
{
    /// <summary>
    /// Evaluates whether <paramref name="objectIndex"/> is relevant to the connection at <paramref name="connectionSlot"/> for the current write frame.
    /// </summary>
    /// <param name="connectionSlot">The zero-based connection slot index.</param>
    /// <param name="view">The connection's view parameters.</param>
    /// <param name="objectIndex">The zero-based network object index.</param>
    /// <param name="policy">The object's <see cref="NetInterestPolicy"/>.</param>
    /// <param name="ownerConnectionId">The object's owning connection identifier, or <see cref="NetConnectionId.Invalid"/> if unowned.</param>
    /// <param name="objectTeamMask">The object's team visibility bitmask.</param>
    /// <returns><see langword="true"/> if the object should be replicated to the connection; otherwise, <see langword="false"/>.</returns>
    bool EvaluateRelevancy(
        int connectionSlot,
        in NetConnectionView view,
        int objectIndex,
        NetInterestPolicy policy,
        NetConnectionId ownerConnectionId,
        uint objectTeamMask);

    /// <summary>
    /// Advances the internal write-frame counter for <paramref name="connectionSlot"/> used to drive border hysteresis.
    /// </summary>
    /// <param name="connectionSlot">The zero-based connection slot index.</param>
    void AdvanceWriteFrame(int connectionSlot);

    /// <summary>
    /// Clears all hysteresis and filter state for <paramref name="connectionSlot"/>.
    /// </summary>
    /// <param name="connectionSlot">The zero-based connection slot index.</param>
    void ClearConnection(int connectionSlot);

    /// <summary>
    /// Clears any filter state referencing <paramref name="objectIndex"/> across all connections.
    /// </summary>
    /// <param name="objectIndex">The zero-based network object index.</param>
    void ClearObject(int objectIndex);
}
