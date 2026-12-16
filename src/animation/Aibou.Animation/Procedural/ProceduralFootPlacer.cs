using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Animation.Procedural;

/// <summary>
/// Computes procedural foot-plant targets, sinusoidal stride lift arcs, and pelvis drop compensation
/// so legs never overstretch on uneven slopes or stairs.
/// </summary>
public static class ProceduralFootPlacer
{
    /// <summary>
    /// Evaluates a smooth foot stride position between <paramref name="startFootPos"/> and <paramref name="endFootPos"/>
    /// with a sinusoidal vertical arc of <c>Sin(phase * π) * stepHeight</c>.
    /// </summary>
    /// <param name="startFootPos">World-space lift-off foot position.</param>
    /// <param name="endFootPos">World-space plant target foot position.</param>
    /// <param name="phase">Normalized stride phase in <c>[0, 1]</c>.</param>
    /// <param name="stepHeight">Maximum vertical lift height at mid-stride.</param>
    /// <returns>The evaluated world-space foot position.</returns>
    public static Vector3 EvaluateStrideArc(
        Vector3 startFootPos,
        Vector3 endFootPos,
        float phase,
        float stepHeight)
    {
        float t = System.Math.Clamp(phase, 0f, 1f);
        Vector3 linear = Vector3.Lerp(startFootPos, endFootPos, t);
        float lift = MathF.Sin(t * MathF.PI) * MathF.Max(0f, stepHeight);
        return new Vector3(linear.X, linear.Y + lift, linear.Z);
    }

    /// <summary>
    /// Computes the non-negative vertical pelvis drop required so neither leg overstretches on uneven ground.
    /// </summary>
    /// <param name="leftFootHeight">World-space Y coordinate of the left foot target.</param>
    /// <param name="rightFootHeight">World-space Y coordinate of the right foot target.</param>
    /// <param name="nominalPelvisHeight">Unadjusted world-space Y coordinate of the pelvis/hips.</param>
    /// <param name="maxLegReach">Maximum straight-leg vertical reach from pelvis to foot.</param>
    /// <param name="maxDrop">Upper bound on the allowed pelvis drop distance.</param>
    /// <returns>A non-negative drop distance in <c>[0, maxDrop]</c> to subtract from the pelvis Y position.</returns>
    public static float ComputePelvisDrop(
        float leftFootHeight,
        float rightFootHeight,
        float nominalPelvisHeight,
        float maxLegReach,
        float maxDrop = 0.5f)
    {
        float lowestFoot = MathF.Min(leftFootHeight, rightFootHeight);
        float requiredReach = nominalPelvisHeight - lowestFoot;
        if (requiredReach <= maxLegReach)
        {
            return 0f;
        }

        return System.Math.Clamp(requiredReach - maxLegReach, 0f, MathF.Max(0f, maxDrop));
    }

    /// <summary>
    /// Computes a grounded foot IK target offset along <paramref name="groundNormal"/>, clamped within <paramref name="maxLegReach"/>
    /// from <paramref name="hipWorldPos"/>, and reports any pelvis drop required to reach the ground without overstretching.
    /// </summary>
    /// <param name="hipWorldPos">World-space hip joint position.</param>
    /// <param name="groundHitPos">World-space ground raycast hit point.</param>
    /// <param name="groundNormal">World-space surface normal at the hit point.</param>
    /// <param name="footHeightOffset">Ankle-to-sole vertical clearance along <paramref name="groundNormal"/>.</param>
    /// <param name="maxLegReach">Maximum straight-leg reach distance.</param>
    /// <param name="clampedFootTarget">Output foot target position clamped to <paramref name="maxLegReach"/>.</param>
    /// <param name="pelvisDropRequired">Output non-negative vertical drop needed if the ground lies beyond <paramref name="maxLegReach"/>.</param>
    public static void ComputeFootPlacement(
        Vector3 hipWorldPos,
        Vector3 groundHitPos,
        Vector3 groundNormal,
        float footHeightOffset,
        float maxLegReach,
        out Vector3 clampedFootTarget,
        out float pelvisDropRequired)
    {
        Vector3 normal = groundNormal.NormalizeSafe(Vector3.UnitY);
        Vector3 desiredTarget = groundHitPos + (normal * footHeightOffset);

        Vector3 offset = desiredTarget - hipWorldPos;
        float distance = offset.Length();
        float reach = MathF.Max(0f, maxLegReach);

        if (distance <= reach || distance <= 1e-6f)
        {
            clampedFootTarget = desiredTarget;
            pelvisDropRequired = 0f;
            return;
        }

        clampedFootTarget = hipWorldPos + (offset * (reach / distance));
        pelvisDropRequired = MathF.Max(0f, (hipWorldPos.Y - desiredTarget.Y) - reach);
    }
}
