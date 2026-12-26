using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Rendering.PostProcess;

/// <summary>A spatial influence volume for a post-process profile.</summary>
public struct PostProcessVolume
{
    /// <summary>Spatial bounds of the volume.</summary>
    public BoundingBox Bounds;
    /// <summary>Profile blended into the scene.</summary>
    public PostProcessProfile Profile;
    /// <summary>Outside-distance at which the volume reaches zero influence.</summary>
    public float BlendDistance;
    /// <summary>Higher values are applied after lower-priority volumes.</summary>
    public int Priority;
    /// <summary>Whether the volume affects every camera position.</summary>
    public bool IsUnbound;
    /// <summary>Whether the volume contributes to the stack.</summary>
    public bool Enabled;
    /// <summary>Influence multiplier applied after spatial falloff.</summary>
    public float Weight;

    /// <summary>Initializes a bounded post-process volume.</summary>
    public PostProcessVolume(BoundingBox bounds, PostProcessProfile profile,
        float blendDistance = 0f, int priority = 0, bool isUnbound = false, float weight = 1f)
    {
        Bounds = bounds;
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        BlendDistance = MathF.Max(0f, blendDistance);
        Priority = priority;
        IsUnbound = isUnbound;
        Enabled = true;
        Weight = Math.Clamp(weight, 0f, 1f);
    }

    internal readonly float GetWeight(Vector3 position)
    {
        if (!Enabled || !float.IsFinite(Weight) || Weight <= 0f)
        {
            return 0f;
        }

        if (IsUnbound)
        {
            return Weight;
        }

        Vector3 outside = Vector3.Max(Vector3.Max(Bounds.Min - position, position - Bounds.Max), Vector3.Zero);
        float distance = outside.Length();
        if (distance == 0f)
        {
            return Weight;
        }

        return BlendDistance > 0f
            ? Math.Clamp(1f - distance / BlendDistance, 0f, 1f) * Weight
            : 0f;
    }
}
