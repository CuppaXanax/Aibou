namespace Aibou.Animation.Vector;

/// <summary>One rendered frame retained by changed-frame rendering.</summary>
public sealed class VectorChangedFrame(
    int frame,
    VectorInspectionImage image,
    int changedPixelCount,
    float changedPixelRatio)
{
    /// <summary>Gets the zero-based frame number.</summary>
    public int Frame { get; } = frame;
    /// <summary>Gets the rendered tightly packed RGBA8 image.</summary>
    public VectorInspectionImage Image { get; } = image;
    /// <summary>Gets changed pixels relative to the preceding rendered frame, or the whole frame if first.</summary>
    public int ChangedPixelCount { get; } = changedPixelCount;
    /// <summary>Gets the changed-pixel ratio in the inclusive range zero to one.</summary>
    public float ChangedPixelRatio { get; } = changedPixelRatio;
}
