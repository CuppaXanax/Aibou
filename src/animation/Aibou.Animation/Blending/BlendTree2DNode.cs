using System.Numerics;

namespace Aibou.Animation.Blending;

/// <summary>
/// Represents a single 2D sample point in a Cartesian blend tree mapping a 2D coordinate to a clip or pose index.
/// </summary>
/// <param name="Position">2D parameter coordinate at which this sample has full weight.</param>
/// <param name="ClipIndex">Index of the animation clip or pose represented by this node.</param>
public readonly record struct BlendTree2DNode(Vector2 Position, int ClipIndex);
