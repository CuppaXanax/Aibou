namespace Aibou.World;

/// <summary>
/// Defines a phase-scheduled simulation system that operates in batch over <see cref="EntityWorld"/> component tables and transforms.
/// </summary>
public interface IWorldSystem
{
    /// <summary>Specifies the world tick phase in which <see cref="Execute"/> runs.</summary>
    TickPhase Phase { get; }
    /// <summary>Declares component read/write access for conflict-aware scheduling; <see langword="null"/> means no access metadata is provided.</summary>
    SystemAccessDescriptor? Access => null;
    /// <summary>Runs this system for its scheduled world phase.</summary>
    void Execute(EntityWorld world, float deltaTime);
}
