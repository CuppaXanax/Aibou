using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Animation.IK;

/// <summary>
/// Aims a skeleton joint (such as a head, eye, or turret) toward a world-space target
/// with configurable local forward axis, yaw/pitch angular limits, blend weight, and smooth damping.
/// </summary>
public sealed class LookAtConstraint
{
    private Quaternion _smoothedLocalRotation = Quaternion.Identity;
    private bool _hasSmoothedState;

    /// <summary>Gets or sets the bone's local forward axis (defaults to <c>-Z</c> for right-handed Y-up rigs).</summary>
    public Vector3 LocalForwardAxis { get; set; } = -Vector3.UnitZ;

    /// <summary>Gets or sets the world-space up reference axis (defaults to <c>+Y</c>).</summary>
    public Vector3 WorldUpAxis { get; set; } = Vector3.UnitY;

    /// <summary>Gets or sets the maximum absolute yaw angle in radians relative to the base animated pose.</summary>
    public float MaxYawRadians { get; set; } = MathF.PI * 0.5f;

    /// <summary>Gets or sets the maximum absolute pitch angle in radians relative to the base animated pose.</summary>
    public float MaxPitchRadians { get; set; } = MathF.PI * 0.35f;

    /// <summary>Gets or sets the constraint blend weight in <c>[0, 1]</c>.</summary>
    public float Weight { get; set; } = 1f;

    /// <summary>
    /// Gets or sets the exponential smoothing speed (per second). A value of <c>0</c> snaps immediately without damping.
    /// </summary>
    public float SmoothSpeed { get; set; }

    /// <summary>Clears any internal smoothed rotation state so the next update snaps cleanly.</summary>
    public void Reset()
    {
        _smoothedLocalRotation = Quaternion.Identity;
        _hasSmoothedState = false;
    }

    /// <summary>
    /// Applies the look-at constraint to <paramref name="jointIndex"/> in <paramref name="pose"/> in skeleton space
    /// without heap allocations.
    /// </summary>
    /// <param name="pose">Skeleton pose modified in place.</param>
    /// <param name="skeleton">Skeleton defining joint hierarchy.</param>
    /// <param name="jointIndex">Joint index to aim.</param>
    /// <param name="worldTarget">Target position in skeleton space.</param>
    /// <param name="deltaTimeSeconds">Elapsed frame time in seconds for smooth damping.</param>
    public void Apply(
        SkeletonPose pose,
        AibouSkeleton skeleton,
        int jointIndex,
        Vector3 worldTarget,
        float deltaTimeSeconds) =>
        Apply(pose, skeleton, jointIndex, worldTarget, deltaTimeSeconds, Matrix4x4.Identity);

    /// <summary>
    /// Applies the look-at constraint to <paramref name="jointIndex"/> in <paramref name="pose"/> using
    /// <paramref name="rootWorldTransform"/> without heap allocations.
    /// </summary>
    /// <param name="pose">Skeleton pose modified in place.</param>
    /// <param name="skeleton">Skeleton defining joint hierarchy.</param>
    /// <param name="jointIndex">Joint index to aim.</param>
    /// <param name="worldTarget">Target position in world space.</param>
    /// <param name="deltaTimeSeconds">Elapsed frame time in seconds for smooth damping.</param>
    /// <param name="rootWorldTransform">Character root world transform.</param>
    public void Apply(
        SkeletonPose pose,
        AibouSkeleton skeleton,
        int jointIndex,
        Vector3 worldTarget,
        float deltaTimeSeconds,
        Matrix4x4 rootWorldTransform)
    {
        int jointCount = System.Math.Min(pose.JointCount, skeleton.Joints.Length);
        if ((uint)jointIndex >= (uint)jointCount)
        {
            return;
        }

        float clampedWeight = System.Math.Clamp(Weight, 0f, 1f);
        if (clampedWeight <= 0f)
        {
            return;
        }

        Vector3 targetModel = worldTarget;
        Vector3 upModel = WorldUpAxis.NormalizeSafe(Vector3.UnitY);
        if (rootWorldTransform != Matrix4x4.Identity && Matrix4x4.Invert(rootWorldTransform, out Matrix4x4 invRoot))
        {
            targetModel = Vector3.Transform(worldTarget, invRoot);
            upModel = Vector3.TransformNormal(upModel, invRoot).NormalizeSafe(Vector3.UnitY);
        }

        TwoBoneIKSolver.EvaluateJointGlobal(pose, skeleton, jointIndex, out Vector3 jointPos, out _, out Quaternion parentGlobalRot);

        Vector3 toTargetModel = targetModel - jointPos;
        if (!toTargetModel.TryNormalize(out Vector3 targetDirModel))
        {
            return;
        }

        Quaternion invParent = Quaternion.Conjugate(parentGlobalRot);
        Vector3 localTargetDir = Vector3.Transform(targetDirModel, invParent).NormalizeSafe(-Vector3.UnitZ);
        Vector3 localUp = Vector3.Transform(upModel, invParent).NormalizeSafe(Vector3.UnitY);
        Vector3 localForward = LocalForwardAxis.NormalizeSafe(-Vector3.UnitZ);

        Quaternion baseLocalRot = SkeletonPose.NormalizeOrIdentity(pose.LocalRotations[jointIndex]);
        Vector3 baseForward = Vector3.Transform(localForward, baseLocalRot).NormalizeSafe(localForward);

        // Express target direction in a canonical reference frame where -Z is baseForward and +Y is localUp.
        Quaternion refFrame = QuaternionMathExtensions.LookRotation(baseForward, localUp);
        Vector3 relDir = Vector3.Transform(localTargetDir, Quaternion.Conjugate(refFrame));

        float yaw = MathF.Atan2(-relDir.X, -relDir.Z);
        float horizontal = MathF.Sqrt((relDir.X * relDir.X) + (relDir.Z * relDir.Z));
        float pitch = MathF.Atan2(relDir.Y, horizontal);

        float maxYaw = System.Math.Clamp(MaxYawRadians, 0f, MathF.PI);
        float maxPitch = System.Math.Clamp(MaxPitchRadians, 0f, MathF.PI * 0.499f);
        yaw = System.Math.Clamp(yaw, -maxYaw, maxYaw);
        pitch = System.Math.Clamp(pitch, -maxPitch, maxPitch);

        (float sinPitch, float cosPitch) = MathF.SinCos(pitch);
        (float sinYaw, float cosYaw) = MathF.SinCos(yaw);
        Vector3 clampedRelDir = new(-sinYaw * cosPitch, sinPitch, -cosYaw * cosPitch);
        Vector3 clampedLocalDir = Vector3.Transform(clampedRelDir, refFrame).NormalizeSafe(baseForward);

        Quaternion alignToCanonicalForward = QuaternionMathExtensions.FromToRotation(localForward, -Vector3.UnitZ);
        Quaternion targetLocalRot = SkeletonPose.NormalizeOrIdentity(
            QuaternionMathExtensions.LookRotation(clampedLocalDir, localUp) * alignToCanonicalForward);

        Quaternion desiredRot = clampedWeight < 1f
            ? SkeletonPose.NormalizeOrIdentity(Quaternion.Slerp(baseLocalRot, targetLocalRot, clampedWeight))
            : targetLocalRot;

        if (SmoothSpeed > 0f && deltaTimeSeconds > 0f && float.IsFinite(deltaTimeSeconds))
        {
            if (!_hasSmoothedState)
            {
                _smoothedLocalRotation = desiredRot;
                _hasSmoothedState = true;
            }
            else
            {
                float blend = 1f - MathF.Exp(-SmoothSpeed * deltaTimeSeconds);
                _smoothedLocalRotation = SkeletonPose.NormalizeOrIdentity(
                    Quaternion.Slerp(_smoothedLocalRotation, desiredRot, System.Math.Clamp(blend, 0f, 1f)));
            }

            pose.LocalRotations[jointIndex] = _smoothedLocalRotation;
        }
        else
        {
            _smoothedLocalRotation = desiredRot;
            _hasSmoothedState = true;
            pose.LocalRotations[jointIndex] = desiredRot;
        }
    }
}
