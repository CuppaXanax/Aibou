namespace Aibou.VFX;

internal readonly record struct EventRoute(VFXParticleEventKind Kind, int Target, int Count, float InheritVelocity);
