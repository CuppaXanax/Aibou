using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Animation.IK;

/// <summary>
/// Analytic law-of-cosines two-bone inverse kinematics solver with pole-vector plane alignment
/// and NaN-free clamping for unreachable or degenerate targets.
/// </summary>
public static class TwoBoneIKSolver
{
    private const float MinBoneLength = 1e-5f;
    private const float ReachEpsilon = 1e-4f;

    /// <summary>
    /// Computes world-space delta rotations for the root and middle joints of a two-bone chain
    /// to place the tip joint at <paramref name="targetPos"/> while aligning the bend plane toward <paramref name="poleTarget"/>.
    /// </summary>
    /// <param name="rootPos">Current position of the root joint (for example hip or shoulder).</param>
    /// <param name="midPos">Current position of the middle joint (for example knee or elbow).</param>
    /// <param name="tipPos">Current position of the end-effector joint (for example ankle or wrist).</param>
    /// <param name="targetPos">Desired end-effector target position.</param>
    /// <param name="poleTarget">Pole target position controlling the bend plane direction.</param>
    /// <param name="weight">Solver blend weight in <c>[0, 1]</c>.</param>
    /// <param name="rootDeltaRot">Output delta rotation to apply to the root joint.</param>
    /// <param name="midDeltaRot">Output delta rotation to apply to the middle joint after <paramref name="rootDeltaRot"/>.</param>
    public static void Solve(
        Vector3 rootPos,
        Vector3 midPos,
        Vector3 tipPos,
        Vector3 targetPos,
        Vector3 poleTarget,
        float weight,
        out Quaternion rootDeltaRot,
        out Quaternion midDeltaRot)
    {
        float clampedWeight = System.Math.Clamp(weight, 0f, 1f);
        if (clampedWeight <= 0f || !float.IsFinite(clampedWeight))
        {
            rootDeltaRot = Quaternion.Identity;
            midDeltaRot = Quaternion.Identity;
            return;
        }

        Vector3 upperVec = midPos - rootPos;
        Vector3 lowerVec = tipPos - midPos;
        float upperLen = upperVec.Length();
        float lowerLen = lowerVec.Length();

        if (upperLen <= MinBoneLength || lowerLen <= MinBoneLength || !float.IsFinite(upperLen) || !float.IsFinite(lowerLen))
        {
            rootDeltaRot = Quaternion.Identity;
            midDeltaRot = Quaternion.Identity;
            return;
        }

        Vector3 toTarget = targetPos - rootPos;
        float targetDist = toTarget.Length();
        Vector3 targetDir = targetDist > MinBoneLength
            ? toTarget / targetDist
            : upperVec / upperLen;

        float minReach = MathF.Abs(upperLen - lowerLen) + ReachEpsilon;
        float maxReach = upperLen + lowerLen - ReachEpsilon;
        if (maxReach < minReach)
        {
            maxReach = minReach;
        }

        float clampedDist = System.Math.Clamp(targetDist, minReach, maxReach);

        // Compute the pole direction orthogonal to the root-to-target axis.
        Vector3 poleProjected = (poleTarget - rootPos).ProjectOnPlane(targetDir);
        if (!poleProjected.TryNormalize(out Vector3 poleDir))
        {
            Vector3 currentBend = upperVec.ProjectOnPlane(targetDir);
            if (!currentBend.TryNormalize(out poleDir))
            {
                GeometryMath.BuildOrthonormalBasis(targetDir, out poleDir, out _);
            }
        }

        // Law of cosines for the root angle between root->target and root->mid.
        float cosAlpha = ((upperLen * upperLen) + (clampedDist * clampedDist) - (lowerLen * lowerLen)) /
                         (2f * upperLen * clampedDist);
        cosAlpha = System.Math.Clamp(cosAlpha, -1f, 1f);
        float sinAlpha = MathF.Sqrt(MathF.Max(0f, 1f - (cosAlpha * cosAlpha)));

        Vector3 desiredUpperDir = ((targetDir * cosAlpha) + (poleDir * sinAlpha)).NormalizeSafe(targetDir);
        Vector3 desiredMidPos = rootPos + (desiredUpperDir * upperLen);
        Vector3 desiredTipPos = rootPos + (targetDir * clampedDist);
        Vector3 desiredLowerDir = (desiredTipPos - desiredMidPos).NormalizeSafe(targetDir);

        Vector3 currentUpperDir = upperVec / upperLen;
        Quaternion fullRootDelta = QuaternionMathExtensions.FromToRotation(currentUpperDir, desiredUpperDir);

        Vector3 rotatedLowerDir = Vector3.Transform(lowerVec / lowerLen, fullRootDelta).NormalizeSafe(desiredLowerDir);
        Quaternion fullMidDelta = QuaternionMathExtensions.FromToRotation(rotatedLowerDir, desiredLowerDir);

        if (clampedWeight < 1f)
        {
            rootDeltaRot = SkeletonPose.NormalizeOrIdentity(Quaternion.Slerp(Quaternion.Identity, fullRootDelta, clampedWeight));
            midDeltaRot = SkeletonPose.NormalizeOrIdentity(Quaternion.Slerp(Quaternion.Identity, fullMidDelta, clampedWeight));
        }
        else
        {
            rootDeltaRot = SkeletonPose.NormalizeOrIdentity(fullRootDelta);
            midDeltaRot = SkeletonPose.NormalizeOrIdentity(fullMidDelta);
        }
    }

    /// <summary>
    /// Solves two-bone inverse kinematics directly on <paramref name="pose"/> in skeleton model space without heap allocations.
    /// </summary>
    /// <param name="pose">Target skeleton pose modified in place.</param>
    /// <param name="skeleton">Skeleton defining parent hierarchy.</param>
    /// <param name="rootJoint">Root joint index of the two-bone chain.</param>
    /// <param name="midJoint">Middle joint index of the two-bone chain.</param>
    /// <param name="tipJoint">Tip (end-effector) joint index of the two-bone chain.</param>
    /// <param name="targetWorldPos">Desired target position in skeleton space.</param>
    /// <param name="poleWorldPos">Pole target position in skeleton space.</param>
    /// <param name="weight">Solver blend weight in <c>[0, 1]</c>.</param>
    public static void SolveInPose(
        SkeletonPose pose,
        AibouSkeleton skeleton,
        int rootJoint,
        int midJoint,
        int tipJoint,
        Vector3 targetWorldPos,
        Vector3 poleWorldPos,
        float weight = 1f) =>
        SolveInPose(pose, skeleton, rootJoint, midJoint, tipJoint, targetWorldPos, poleWorldPos, weight, Matrix4x4.Identity);

    /// <summary>
    /// Solves two-bone inverse kinematics directly on <paramref name="pose"/> using <paramref name="rootWorldTransform"/>
    /// to convert world-space targets into skeleton space without heap allocations.
    /// </summary>
    /// <param name="pose">Target skeleton pose modified in place.</param>
    /// <param name="skeleton">Skeleton defining parent hierarchy.</param>
    /// <param name="rootJoint">Root joint index of the two-bone chain.</param>
    /// <param name="midJoint">Middle joint index of the two-bone chain.</param>
    /// <param name="tipJoint">Tip (end-effector) joint index of the two-bone chain.</param>
    /// <param name="targetWorldPos">Desired target position in world space.</param>
    /// <param name="poleWorldPos">Pole target position in world space.</param>
    /// <param name="weight">Solver blend weight in <c>[0, 1]</c>.</param>
    /// <param name="rootWorldTransform">Character root world transform.</param>
    public static void SolveInPose(
        SkeletonPose pose,
        AibouSkeleton skeleton,
        int rootJoint,
        int midJoint,
        int tipJoint,
        Vector3 targetWorldPos,
        Vector3 poleWorldPos,
        float weight,
        Matrix4x4 rootWorldTransform)
    {
        int jointCount = System.Math.Min(pose.JointCount, skeleton.Joints.Length);
        if ((uint)rootJoint >= (uint)jointCount ||
            (uint)midJoint >= (uint)jointCount ||
            (uint)tipJoint >= (uint)jointCount)
        {
            return;
        }

        Vector3 targetLocal = targetWorldPos;
        Vector3 poleLocal = poleWorldPos;
        if (rootWorldTransform != Matrix4x4.Identity && Matrix4x4.Invert(rootWorldTransform, out Matrix4x4 invRoot))
        {
            targetLocal = Vector3.Transform(targetWorldPos, invRoot);
            poleLocal = Vector3.Transform(poleWorldPos, invRoot);
        }

        EvaluateJointGlobal(pose, skeleton, rootJoint, out Vector3 rootPos, out Quaternion rootGlobalRot, out Quaternion rootParentRot);
        EvaluateJointGlobal(pose, skeleton, midJoint, out Vector3 midPos, out Quaternion midGlobalRot, out _);
        EvaluateJointGlobal(pose, skeleton, tipJoint, out Vector3 tipPos, out _, out _);

        Solve(rootPos, midPos, tipPos, targetLocal, poleLocal, weight, out Quaternion rootDeltaRot, out Quaternion midDeltaRot);

        Quaternion newRootGlobalRot = SkeletonPose.NormalizeOrIdentity(rootDeltaRot * rootGlobalRot);
        pose.LocalRotations[rootJoint] = SkeletonPose.NormalizeOrIdentity(Quaternion.Conjugate(rootParentRot) * newRootGlobalRot);

        // Recompute the mid joint's parent global rotation after updating the root joint.
        EvaluateJointGlobal(pose, skeleton, midJoint, out _, out _, out Quaternion updatedMidParentRot);
        Quaternion midAfterRoot = SkeletonPose.NormalizeOrIdentity(rootDeltaRot * midGlobalRot);
        Quaternion newMidGlobalRot = SkeletonPose.NormalizeOrIdentity(midDeltaRot * midAfterRoot);
        pose.LocalRotations[midJoint] = SkeletonPose.NormalizeOrIdentity(Quaternion.Conjugate(updatedMidParentRot) * newMidGlobalRot);
    }

    internal static void EvaluateJointGlobal(
        SkeletonPose pose,
        AibouSkeleton skeleton,
        int jointIndex,
        out Vector3 globalPos,
        out Quaternion globalRot,
        out Quaternion parentGlobalRot)
    {
        SkeletonJoint[] joints = skeleton.Joints;
        int count = System.Math.Min(pose.JointCount, joints.Length);

        if ((uint)jointIndex >= (uint)count)
        {
            globalPos = Vector3.Zero;
            globalRot = parentGlobalRot = Quaternion.Identity;
            return;
        }

        // Fold offsets toward the root in constant space. As in ComputeGlobalPose,
        // each parent's scale applies only to its immediate child's local offset.
        Vector3 offset = Vector3.Zero;
        parentGlobalRot = Quaternion.Identity;
        int child = jointIndex;
        int parent = joints[child].ParentIndex;
        int remaining = count;
        while ((uint)parent < (uint)count)
        {
            if (--remaining == 0)
            {
                throw new InvalidOperationException("Skeleton contains a parent cycle.");
            }
            Quaternion rotation = SkeletonPose.NormalizeOrIdentity(pose.LocalRotations[parent]);
            offset = Vector3.Transform(pose.LocalPositions[child] * pose.LocalScales[parent] + offset, rotation);
            parentGlobalRot = SkeletonPose.NormalizeOrIdentity(rotation * parentGlobalRot);
            child = parent;
            parent = joints[child].ParentIndex;
        }

        globalPos = pose.LocalPositions[child] + offset;
        globalRot = SkeletonPose.NormalizeOrIdentity(parentGlobalRot * SkeletonPose.NormalizeOrIdentity(pose.LocalRotations[jointIndex]));
    }
}
