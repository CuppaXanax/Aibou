using Aibou.Animation.Curves;

namespace Aibou.Cinematics.Animation;

internal readonly record struct FloatClipDefinition(string Binding, long Start, long Duration, FloatCurve Curve, int Priority, SequenceBlendMode BlendMode, float Weight, SequenceClipTiming Timing, int Order);
