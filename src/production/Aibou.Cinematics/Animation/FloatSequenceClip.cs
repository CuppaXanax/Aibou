using Aibou.Animation.Curves;

namespace Aibou.Cinematics.Animation;

internal readonly record struct FloatSequenceClip(string Binding, long Start, long End, FloatCurve Curve, int Priority, SequenceBlendMode BlendMode, float Weight, SequenceClipTiming Timing, string Order);
