using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.IK;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Animation.Spring;

/// <summary>
/// Deterministic Verlet secondary-motion solver for VRM-style spring bones (hair, ribbons, cloth, accessories)
/// with fixed-substep clamping, bone-length preservation, sphere/capsule collision push-out, and zero steady-state allocations.
/// </summary>
public sealed class SpringBoneSolver
{
    private readonly SpringBoneJointConfig[] _configs;
    private readonly Vector3[] _currentTails;
    private readonly Vector3[] _prevTails;
    private readonly Vector3[] _localBoneAxes;
    private readonly Quaternion[] _restLocalRotations;
    private readonly bool[] _initialized;
    private readonly float _fixedSubstepSeconds;
    private readonly int _maxSubsteps;

    /// <summary>Gets the number of simulated spring joints.</summary>
    public int JointCount => _configs.Length;

    /// <summary>Gets the configured spring-bone joint definitions.</summary>
    public ReadOnlySpan<SpringBoneJointConfig> Configs => _configs;

    /// <summary>
    /// Initializes a new <see cref="SpringBoneSolver"/> with preallocated Verlet state buffers.
    /// </summary>
    /// <param name="joints">Spring joint configurations ordered parent-before-child.</param>
    /// <param name="fixedSubstepSeconds">Maximum integration substep duration in seconds.</param>
    /// <param name="maxSubsteps">Maximum number of substeps executed per <see cref="Step"/> call.</param>
    public SpringBoneSolver(
        ReadOnlySpan<SpringBoneJointConfig> joints,
        float fixedSubstepSeconds = 1f / 120f,
        int maxSubsteps = 8)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fixedSubstepSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSubsteps);

        _configs = joints.ToArray();
        int count = _configs.Length;
        _currentTails = new Vector3[count];
        _prevTails = new Vector3[count];
        _localBoneAxes = new Vector3[count];
        _restLocalRotations = new Quaternion[count];
        _initialized = new bool[count];
        _fixedSubstepSeconds = fixedSubstepSeconds;
        _maxSubsteps = maxSubsteps;
    }

    /// <summary>Resets all simulated tail positions so they re-initialize cleanly from the next pose.</summary>
    public void Reset()
    {
        Array.Clear(_initialized);
        Array.Clear(_localBoneAxes);
    }

    // Avatar chains can choose a specific child on a branch and animate the spring's target rotation.
    internal void SetAnimatedSegment(int index, Vector3 axis, Quaternion rotation, float length, float radius)
    {
        _localBoneAxes[index] = axis.NormalizeSafe(-Vector3.UnitY);
        _restLocalRotations[index] = SkeletonPose.NormalizeOrIdentity(rotation);
        _configs[index].BoneLength = length;
        _configs[index].HitRadius = radius;
    }

    internal void MoveCenter(Matrix4x4 delta)
    {
        for (int i = 0; i < _configs.Length; i++)
        {
            if (_initialized[i])
            {
                _currentTails[i] = Vector3.Transform(_currentTails[i], delta);
                _prevTails[i] = Vector3.Transform(_prevTails[i], delta);
            }
        }
    }

    /// <summary>Gets the current world-space tail position for simulated spring entry <paramref name="springIndex"/>.</summary>
    /// <param name="springIndex">Zero-based index into <see cref="Configs"/>.</param>
    /// <returns>The current world-space tail position.</returns>
    public Vector3 GetCurrentTailPosition(int springIndex) => _currentTails[springIndex];

    /// <summary>
    /// Advances all configured spring bones by <paramref name="deltaTimeSeconds"/> using deterministic fixed substeps,
    /// resolves sphere and capsule collisions, and writes updated local joint rotations into <paramref name="pose"/>
    /// with zero steady-state allocations.
    /// </summary>
    /// <param name="deltaTimeSeconds">Elapsed frame time in seconds.</param>
    /// <param name="colliders">World-space sphere and capsule colliders.</param>
    /// <param name="windForce">External world-space wind acceleration vector.</param>
    /// <param name="pose">Skeleton pose modified in place.</param>
    /// <param name="skeleton">Skeleton defining parent hierarchy and rest transforms.</param>
    /// <param name="rootWorldTransform">Character root world transform matrix.</param>
    public void Step(
        float deltaTimeSeconds,
        ReadOnlySpan<SpringBoneCollider> colliders,
        Vector3 windForce,
        SkeletonPose pose,
        AibouSkeleton skeleton,
        Matrix4x4 rootWorldTransform)
    {
        if (_configs.Length == 0 || deltaTimeSeconds <= 0f || !float.IsFinite(deltaTimeSeconds))
        {
            return;
        }

        float maxStepTime = _fixedSubstepSeconds * _maxSubsteps;
        float clampedDt = MathF.Min(deltaTimeSeconds, maxStepTime);
        int substeps = System.Math.Clamp((int)MathF.Ceiling(clampedDt / _fixedSubstepSeconds), 1, _maxSubsteps);
        float subDt = clampedDt / substeps;
        float subDtSq = subDt * subDt;

        Matrix4x4.Decompose(rootWorldTransform, out _, out Quaternion rootWorldRot, out _);
        rootWorldRot = SkeletonPose.NormalizeOrIdentity(rootWorldRot);

        int skeletonJointCount = System.Math.Min(pose.JointCount, skeleton.Joints.Length);

        for (int step = 0; step < substeps; step++)
        {
            for (int i = 0; i < _configs.Length; i++)
            {
                ref readonly SpringBoneJointConfig cfg = ref _configs[i];
                int jointIdx = cfg.JointIndex;
                if ((uint)jointIdx >= (uint)skeletonJointCount)
                {
                    continue;
                }

                float boneLength = MathF.Max(1e-4f, cfg.BoneLength);

                TwoBoneIKSolver.EvaluateJointGlobal(
                    pose,
                    skeleton,
                    jointIdx,
                    out Vector3 headModelPos,
                    out _,
                    out Quaternion parentModelRot);

                Vector3 headWorldPos = Vector3.Transform(headModelPos, rootWorldTransform);
                Quaternion parentWorldRot = SkeletonPose.NormalizeOrIdentity(rootWorldRot * parentModelRot);

                if (!_initialized[i])
                {
                    if (_localBoneAxes[i] == Vector3.Zero)
                    {
                        _localBoneAxes[i] = ResolveLocalBoneAxis(skeleton, jointIdx);
                        _restLocalRotations[i] = SkeletonPose.NormalizeOrIdentity(skeleton.Joints[jointIdx].RestLocalTransform.Rotation);
                    }
                    Vector3 initDir = Vector3.Transform(_localBoneAxes[i], parentWorldRot * _restLocalRotations[i]).NormalizeSafe(-Vector3.UnitY);
                    Vector3 initTail = headWorldPos + (initDir * boneLength);
                    _currentTails[i] = initTail;
                    _prevTails[i] = initTail;
                    _initialized[i] = true;
                }

                Vector3 localAxis = _localBoneAxes[i];
                Quaternion restLocalRot = _restLocalRotations[i];
                Quaternion restWorldRot = SkeletonPose.NormalizeOrIdentity(parentWorldRot * restLocalRot);
                Vector3 restWorldDir = Vector3.Transform(localAxis, restWorldRot).NormalizeSafe(-Vector3.UnitY);
                Vector3 restTailPos = headWorldPos + (restWorldDir * boneLength);

                float drag = System.Math.Clamp(cfg.Drag, 0f, 1f);
                float damping = MathF.Pow(1f - drag, subDt * 60f);
                Vector3 inertia = (_currentTails[i] - _prevTails[i]) * damping;

                Vector3 gravityDir = cfg.GravityDirection.NormalizeSafe(-Vector3.UnitY);
                Vector3 externalAccel = (gravityDir * cfg.GravityPower) + windForce;
                Vector3 stiffnessAccel = (restTailPos - _currentTails[i]) * MathF.Max(0f, cfg.Stiffness);

                Vector3 nextTail = _currentTails[i] + inertia + ((externalAccel + stiffnessAccel) * subDtSq);

                // Iteratively project onto the exact bone-length sphere and push out of colliders.
                nextTail = headWorldPos + ((nextTail - headWorldPos).NormalizeSafe(restWorldDir) * boneLength);
                if (!colliders.IsEmpty)
                {
                    float hitRadius = MathF.Max(0f, cfg.HitRadius);
                    for (int iter = 0; iter < 4; iter++)
                    {
                        nextTail = ResolveCollisions(nextTail, hitRadius, colliders);
                        nextTail = headWorldPos + ((nextTail - headWorldPos).NormalizeSafe(restWorldDir) * boneLength);
                    }
                }

                _prevTails[i] = _currentTails[i];
                _currentTails[i] = nextTail;

                Vector3 finalDir = (nextTail - headWorldPos).NormalizeSafe(restWorldDir);
                Quaternion deltaWorld = QuaternionMathExtensions.FromToRotation(restWorldDir, finalDir);
                Quaternion newWorldRot = SkeletonPose.NormalizeOrIdentity(deltaWorld * restWorldRot);
                pose.LocalRotations[jointIdx] = SkeletonPose.NormalizeOrIdentity(Quaternion.Conjugate(parentWorldRot) * newWorldRot);
            }
        }
    }

    private static Vector3 ResolveLocalBoneAxis(AibouSkeleton skeleton, int jointIndex)
    {
        SkeletonJoint[] joints = skeleton.Joints;
        for (int i = 0; i < joints.Length; i++)
        {
            if (joints[i].ParentIndex == jointIndex)
            {
                Vector3 childOffset = joints[i].RestLocalTransform.Position;
                if (childOffset.TryNormalize(out Vector3 axis))
                {
                    return axis;
                }
            }
        }

        return -Vector3.UnitY;
    }

    private static Vector3 ResolveCollisions(Vector3 point, float hitRadius, ReadOnlySpan<SpringBoneCollider> colliders)
    {
        for (int c = 0; c < colliders.Length; c++)
        {
            ref readonly SpringBoneCollider col = ref colliders[c];
            float minDist = MathF.Max(0f, col.Radius) + hitRadius;
            if (minDist <= 0f)
            {
                continue;
            }

            Vector3 closest = col.Kind == SpringBoneColliderKind.Capsule
                ? ClosestPointOnSegment(col.CenterA, col.CenterB, point)
                : col.CenterA;

            Vector3 delta = point - closest;
            float distSq = delta.LengthSquared();
            if (distSq < minDist * minDist)
            {
                Vector3 pushDir = distSq > 1e-12f
                    ? delta / MathF.Sqrt(distSq)
                    : Vector3.UnitY;
                point = closest + (pushDir * minDist);
            }
        }

        return point;
    }

    private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 point)
    {
        Vector3 ab = b - a;
        float lenSq = ab.LengthSquared();
        if (lenSq <= 1e-12f)
        {
            return a;
        }

        float t = System.Math.Clamp(Vector3.Dot(point - a, ab) / lenSq, 0f, 1f);
        return a + (ab * t);
    }
}
