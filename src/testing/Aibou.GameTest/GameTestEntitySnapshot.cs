namespace Aibou.GameTest;

/// <summary>
/// Captures the position and host role of a named entity at a specific simulation tick for replay and failure divergence diagnostics.
/// </summary>
/// <param name="Tick">The integer simulation tick when the snapshot was captured.</param>
/// <param name="HostRole">The host role that owns the entity (for example <c>Local</c>, <c>Server</c>, or <c>Client0</c>).</param>
/// <param name="EntityName">The entity's display name or fallback slot identifier.</param>
/// <param name="X">The entity's world X coordinate.</param>
/// <param name="Y">The entity's world Y coordinate.</param>
/// <param name="Z">The entity's world Z coordinate.</param>
public readonly record struct GameTestEntitySnapshot(
    int Tick,
    string HostRole,
    string EntityName,
    float X,
    float Y,
    float Z);
