namespace Aibou.Vfx;

internal readonly record struct EventRoute(VfxParticleEventKind Kind, int Target, int Count, float InheritVelocity);
