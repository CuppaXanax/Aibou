namespace Aibou.World;

public enum TickPhase : byte
{
    PrePhysics = 0,
    FixedPhysics = 1,
    PostPhysics = 2,
    RenderSync = 3
}
