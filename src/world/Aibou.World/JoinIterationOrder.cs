namespace Aibou.World;

/// <summary>Controls the iteration order of an ECS component join.</summary>
public enum JoinIterationOrder
{
    /// <summary>Visit matching entities in ascending entity-slot order, independent of dense-table mutation history.</summary>
    Deterministic,
    /// <summary>Visit matching entities in the current dense order of the smallest required component table.</summary>
    Dense
}
