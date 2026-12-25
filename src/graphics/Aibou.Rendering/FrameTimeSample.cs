namespace Aibou.Rendering;

internal readonly record struct FrameTimeSample(float CurrentSeconds, float PreviousSeconds, bool HasHistory);
