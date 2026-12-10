namespace Aibou.World;

/// <summary>
/// Defines a phase-scheduled simulation system that operates in batch over <see cref="EntityWorld"/> component tables and transforms.
/// </summary>
public interface IWorldSystem
{
    TickPhase Phase { get; }
    SystemAccessDescriptor? Access => null;
    void Execute(EntityWorld world, float deltaTime);
}
