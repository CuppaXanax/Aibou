namespace Aibou.Cinematics.Animation;

internal readonly record struct EventDefinition(long Tick, string Name, int Tag, float Payload, int Order);
