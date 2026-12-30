namespace Aibou.World;

/// <summary>A world-local identity that remains unambiguous after the compact generation wraps.</summary>
public readonly record struct EntityLifetime(EntityId Id, ulong Serial);
