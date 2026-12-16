namespace Aibou.Cinematics.Animation;

internal readonly record struct SequenceEvent(long Tick, string Name, int Tag, float Payload, string Order);
