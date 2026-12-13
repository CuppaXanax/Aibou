namespace Aibou.World;

/// <summary>Specifies tick phase values.</summary>
public enum TickPhase : byte
{
    /// <summary>The pre physics option.</summary>
    PrePhysics = 0,
    /// <summary>The fixed physics option.</summary>
    FixedPhysics = 1,
    /// <summary>The post physics option.</summary>
    PostPhysics = 2,
    /// <summary>The render sync option.</summary>
    RenderSync = 3
}
