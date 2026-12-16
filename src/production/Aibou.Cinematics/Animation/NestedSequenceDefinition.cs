namespace Aibou.Cinematics.Animation;

internal readonly record struct NestedSequenceDefinition(long Start, SequenceDefinition Sequence, int Order);
