using System.Numerics;
using Aibou.Animation.Spring;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Anime;

/// <summary>A single skinned draw with baked view morphs and a fixed pair of expression layers.</summary>
public sealed record AnimeCharacter(AibouMesh Mesh, AibouSkeleton Skeleton, AibouTexture Atlas,
    Vector4 Landmarks, Vector3 SkinShade, Vector3 ClothShade)
{
    /// <summary>Optional secondary segments, in parent-first order.</summary>
    public SpringBoneJointConfig[] Springs { get; init; } = [];

    private static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Compute a compact pose from the camera direction in head-local space.</summary>
    public static Vector4 Pose(Vector3 direction, float blink, float smile)
    {
        float yaw = MathF.Atan2(direction.X, direction.Z) * 180 / MathF.PI;
        float angle = Math.Abs(yaw);
        float side = Math.Sign(yaw) * Smooth(18, 90, angle) * (1 - Smooth(116, 168, angle));
        float slant = Math.Clamp(direction.X / Math.Max(.45f, direction.Z), -1.2f, 1.2f);
        return new(side, slant, Math.Clamp(blink, 0, 1), Math.Clamp(smile, 0, 1));
    }

    /// <summary>Target weights ordered as left, right, delayed left and delayed right.</summary>
    public static Vector4 Weights(float side)
    {
        float left = Math.Max(0, -side);
        float right = Math.Max(0, side);
        float delayed = Smooth(.86f, 1, Math.Abs(side));
        return new(left, right, left * delayed, right * delayed);
    }

    /// <summary>The drawn nose becomes a modeled silhouette near profile.</summary>
    public static float ProfileWeight(float side) => Smooth(.61f, .88f, Math.Abs(side));

    /// <summary>Early turn correction, fading before the profile poses take over.</summary>
    public static float QuarterWeight(float side) => Smooth(0, .074f, Math.Abs(side)) * Smooth(.48f, .08f, Math.Abs(side));
}
