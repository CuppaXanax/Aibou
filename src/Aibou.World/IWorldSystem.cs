namespace Aibou.World;

/// <summary>
/// Composable, phase-scheduled DOD system operating over World tables (Gear 1).
/// </summary>
public interface IWorldSystem
{
    TickPhase Phase { get; }
    void Execute(World world, float deltaTime);
}
