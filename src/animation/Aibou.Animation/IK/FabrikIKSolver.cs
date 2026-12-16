using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Animation.IK;

/// <summary>
/// Multi-bone Forward And Backward Reaching Inverse Kinematics (FABRIK) solver operating directly on caller-supplied spans
/// with optional root pinning and per-joint angular cone constraints.
/// </summary>
public static class FabrikIKSolver
{
    private const float MinDistanceEpsilon = 1e-6f;

    /// <summary>
    /// Solves a multi-bone chain in place so the final joint reaches <paramref name="target"/> within <paramref name="tolerance"/>
    /// without heap allocations.
    /// </summary>
    /// <param name="jointPositions">In-out span of world-space joint positions from root (index 0) to tip (last index).</param>
    /// <param name="boneLengths">Segment lengths between consecutive joints (<c>jointPositions.Length - 1</c> elements).</param>
    /// <param name="target">Desired world-space target position for the tip joint.</param>
    /// <param name="maxIterations">Maximum number of forward-backward passes.</param>
    /// <param name="tolerance">Convergence distance threshold between tip joint and <paramref name="target"/>.</param>
    /// <param name="pinRoot">When <see langword="true"/>, restores the root joint to its initial position on every pass.</param>
    /// <param name="maxConeAngleRadians">
    /// Optional maximum bend angle in radians between consecutive bone segments (in <c>(0, π]</c>).
    /// Values <c>&gt;= π</c> disable angular cone clamping.
    /// </param>
    /// <returns>The number of iterations executed.</returns>
    public static int Solve(
        Span<Vector3> jointPositions,
        ReadOnlySpan<float> boneLengths,
        Vector3 target,
        int maxIterations = 10,
        float tolerance = 1e-4f,
        bool pinRoot = true,
        float maxConeAngleRadians = MathF.PI)
    {
        int jointCount = jointPositions.Length;
        if (jointCount < 2 || boneLengths.Length < jointCount - 1 || maxIterations <= 0)
        {
            return 0;
        }

        int segmentCount = jointCount - 1;
        Vector3 rootOrigin = jointPositions[0];
        float totalLength = 0f;
        for (int i = 0; i < segmentCount; i++)
        {
            totalLength += MathF.Max(0f, boneLengths[i]);
        }

        if (totalLength <= MinDistanceEpsilon)
        {
            return 0;
        }

        bool enforceCone = maxConeAngleRadians > 0f && maxConeAngleRadians < MathF.PI - 1e-4f;
        float tolSq = MathF.Max(0f, tolerance) * MathF.Max(0f, tolerance);

        // If target is beyond full reach and root is pinned, stretch cleanly along the target direction.
        float distToTarget = Vector3.Distance(rootOrigin, target);
        if (pinRoot && distToTarget >= totalLength && !enforceCone)
        {
            Vector3 dir = (target - rootOrigin).NormalizeSafe(Vector3.UnitY);
            jointPositions[0] = rootOrigin;
            for (int i = 0; i < segmentCount; i++)
            {
                jointPositions[i + 1] = jointPositions[i] + (dir * boneLengths[i]);
            }

            return 1;
        }

        int iterations = 0;
        for (int iter = 0; iter < maxIterations; iter++)
        {
            iterations = iter + 1;
            if (Vector3.DistanceSquared(jointPositions[segmentCount], target) <= tolSq)
            {
                break;
            }

            // Forward reaching: place tip at target and pull joints toward the tip.
            jointPositions[segmentCount] = target;
            for (int i = segmentCount - 1; i >= 0; i--)
            {
                Vector3 dir = (jointPositions[i] - jointPositions[i + 1]).NormalizeSafe(Vector3.UnitY);
                jointPositions[i] = jointPositions[i + 1] + (dir * boneLengths[i]);
            }

            // Backward reaching: restore root (if pinned) and pull joints outward while optionally enforcing cone limits.
            if (pinRoot)
            {
                jointPositions[0] = rootOrigin;
            }

            for (int i = 0; i < segmentCount; i++)
            {
                Vector3 dir = (jointPositions[i + 1] - jointPositions[i]).NormalizeSafe(Vector3.UnitY);

                if (enforceCone && i > 0)
                {
                    Vector3 parentDir = (jointPositions[i] - jointPositions[i - 1]).NormalizeSafe(dir);
                    dir = ClampDirectionToCone(parentDir, dir, maxConeAngleRadians);
                }

                jointPositions[i + 1] = jointPositions[i] + (dir * boneLengths[i]);
            }
        }

        return iterations;
    }

    private static Vector3 ClampDirectionToCone(Vector3 parentDir, Vector3 childDir, float maxConeAngleRadians)
    {
        Quaternion delta = QuaternionMathExtensions.FromToRotation(parentDir, childDir);
        delta.DecomposeSwingTwist(parentDir, out Quaternion swing, out _);

        float swingAngle = Quaternion.Identity.AngleRadians(swing);
        if (swingAngle <= maxConeAngleRadians || swingAngle <= 1e-6f)
        {
            return childDir;
        }

        float t = maxConeAngleRadians / swingAngle;
        Quaternion clampedSwing = Quaternion.Slerp(Quaternion.Identity, swing, t);
        return Vector3.Transform(parentDir, clampedSwing).NormalizeSafe(parentDir);
    }
}
