using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>One authored hair or fur strand defined by root-to-tip control points and skinning binding.</summary>
public sealed class GroomStrand
{
    /// <summary>Gets or sets the root-to-tip control points in mesh local space (minimum 2 points).</summary>
    public Vector3[] ControlPoints { get; init; } = [];

    /// <summary>Gets or sets the ribbon width at the strand root in metres.</summary>
    public float RootWidth { get; init; } = 0.004f;

    /// <summary>Gets or sets the ribbon width at the strand tip in metres.</summary>
    public float TipWidth { get; init; } = 0.0012f;

    /// <summary>Gets or sets the primary skeleton bone index driving this strand's motion and velocity.</summary>
    public uint BoneIndex { get; init; }

    /// <summary>Gets or sets the clump identifier used for coherent LOD decimation and self-shadowing.</summary>
    public int ClumpId { get; init; }

    /// <summary>Gets or sets the self-shadowing opacity contribution in [0, 1].</summary>
    public float SelfShadowOpacity { get; init; } = 0.7f;
}
