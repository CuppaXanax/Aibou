namespace Aibou.Animation.Blending;

/// <summary>
/// Represents a single sample point in a 1D blend tree mapping a scalar threshold to a clip or pose index.
/// </summary>
/// <param name="Threshold">Scalar parameter threshold at which this sample has full weight.</param>
/// <param name="ClipIndex">Index of the animation clip or pose represented by this node.</param>
public readonly record struct BlendTree1DNode(float Threshold, int ClipIndex);
