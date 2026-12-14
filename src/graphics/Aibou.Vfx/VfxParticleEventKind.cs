namespace Aibou.Vfx;

/// <summary>
/// Categorizes lifecycle and interaction events raised by a <see cref="ParticleEmitter"/>.
/// </summary>
public enum VfxParticleEventKind
{
    /// <summary>Raised when a new particle is spawned.</summary>
    Spawn = 0,

    /// <summary>Raised when a particle expires at the end of its lifetime.</summary>
    Death = 1,

    /// <summary>Raised when a particle collides with a surface such as the floor plane.</summary>
    Collision = 2,
}
