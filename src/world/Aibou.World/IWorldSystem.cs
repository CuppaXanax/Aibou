namespace Aibou.World;

/// <summary>
/// Defines a phase-scheduled simulation system that operates in batch over <see cref="EntityWorld"/> component tables and transforms.
/// </summary>
public interface IWorldSystem
{
    /// <summary>Gets the phase.</summary>
    TickPhase Phase { get; }
    /// <summary>Gets the access.</summary>
    SystemAccessDescriptor? Access => null;
    /// <summary>Performs the execute operation.</summary>
    void Execute(EntityWorld world, float deltaTime);
}
