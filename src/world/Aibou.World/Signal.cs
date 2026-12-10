namespace Aibou.World;

/// <summary>
/// Represents an unmanaged gameplay signal emitted from a source entity to a target entity (or routed via <see cref="SignalBus"/> connections when <see cref="Target"/> is invalid).
/// </summary>
public readonly record struct Signal(EntityId Source, EntityId Target, SignalId Id, float Value = 0f);
