namespace Aibou.World;

/// <summary>
/// Defines a phase-scheduled simulation system that operates in batch over <see cref="World"/> component tables and transforms.
/// </summary>
public interface IWorldSystem
{
    TickPhase Phase { get; }
    void Execute(World world, float deltaTime);
}
