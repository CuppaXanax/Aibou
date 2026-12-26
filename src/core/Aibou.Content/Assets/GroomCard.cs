using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>One authored hair card strip defined by a root-to-tip center line, normals, and width.</summary>
public sealed class GroomCard
{
    /// <summary>Gets or sets the root-to-tip center-line positions in mesh local space (minimum 2 points).</summary>
    public Vector3[] CenterLine { get; init; } = [];

    /// <summary>Gets or sets optional per-point surface normals; empty derives normals from the card curvature.</summary>
    public Vector3[] Normals { get; init; } = [];

    /// <summary>Gets or sets the half-width of the card in metres.</summary>
    public float HalfWidth { get; init; } = 0.018f;

    /// <summary>Gets or sets the primary skeleton bone index driving this card's motion and velocity.</summary>
    public uint BoneIndex { get; init; }

    /// <summary>Gets or sets the clump identifier used for self-shadowing.</summary>
    public int ClumpId { get; init; }

    /// <summary>Gets or sets the self-shadowing opacity contribution in [0, 1].</summary>
    public float SelfShadowOpacity { get; init; } = 0.65f;
}
