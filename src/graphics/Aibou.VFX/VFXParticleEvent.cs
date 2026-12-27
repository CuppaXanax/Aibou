using System.Numerics;

namespace Aibou.VFX;

/// <summary>
/// Immutable payload describing a particle lifecycle or collision event.
/// </summary>
/// <param name="Kind">The kind of particle event.</param>
/// <param name="Position">Particle position when the event occurred.</param>
/// <param name="Velocity">Particle velocity when the event occurred.</param>
public readonly record struct VFXParticleEvent(VFXParticleEventKind Kind, Vector3 Position, Vector3 Velocity);
