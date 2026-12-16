using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Animation.Blending;

/// <summary>
/// Stores preallocated flat local-space translation, rotation, and scale arrays for a skeleton pose
/// to enable zero-allocation blending, inverse kinematics, and retargeting.
/// </summary>
public sealed class SkeletonPose
{
    /// <summary>Gets the local-space joint positions.</summary>
    public Vector3[] LocalPositions { get; }

    /// <summary>Gets the local-space joint rotations.</summary>
    public Quaternion[] LocalRotations { get; }

    /// <summary>Gets the local-space joint scales.</summary>
    public Vector3[] LocalScales { get; }

    /// <summary>Gets the number of joints in this pose.</summary>
    public int JointCount { get; }

    /// <summary>
    /// Initializes a new <see cref="SkeletonPose"/> with identity local transforms for <paramref name="jointCount"/> joints.
    /// </summary>
    /// <param name="jointCount">Number of joints to allocate.</param>
    public SkeletonPose(int jointCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(jointCount);

        JointCount = jointCount;
        LocalPositions = new Vector3[jointCount];
        LocalRotations = new Quaternion[jointCount];
        LocalScales = new Vector3[jointCount];

        for (int i = 0; i < jointCount; i++)
        {
            LocalPositions[i] = Vector3.Zero;
            LocalRotations[i] = Quaternion.Identity;
            LocalScales[i] = Vector3.One;
        }
    }

    /// <summary>
    /// Initializes a new <see cref="SkeletonPose"/> sized to <paramref name="skeleton"/> and populated with its bind pose.
    /// </summary>
    /// <param name="skeleton">Skeleton defining joint count and rest local transforms.</param>
    public SkeletonPose(AibouSkeleton skeleton)
        : this(skeleton.Joints.Length)
    {
        ResetToBindPose(skeleton);
    }

    /// <summary>Copies all local TRS values from <paramref name="source"/> into this pose.</summary>
    /// <param name="source">Source pose to copy from.</param>
    public void CopyFrom(SkeletonPose source)
    {
        int count = System.Math.Min(JointCount, source.JointCount);
        Array.Copy(source.LocalPositions, LocalPositions, count);
        Array.Copy(source.LocalRotations, LocalRotations, count);
        Array.Copy(source.LocalScales, LocalScales, count);
    }

    /// <summary>Resets all joints in this pose to the rest local transforms of <paramref name="skeleton"/>.</summary>
    /// <param name="skeleton">Skeleton whose rest transforms will be copied.</param>
    public void ResetToBindPose(AibouSkeleton skeleton)
    {
        SkeletonJoint[] joints = skeleton.Joints;
        int count = System.Math.Min(JointCount, joints.Length);
        for (int i = 0; i < count; i++)
        {
            Transform rest = joints[i].RestLocalTransform;
            LocalPositions[i] = rest.Position;
            LocalRotations[i] = NormalizeOrIdentity(rest.Rotation);
            LocalScales[i] = rest.Scale;
        }
    }

    /// <summary>
    /// Evaluates model-space global positions and rotations for every joint in <paramref name="skeleton"/>
    /// into caller-supplied spans without heap allocations.
    /// </summary>
    /// <param name="skeleton">Skeleton defining parent hierarchy.</param>
    /// <param name="globalPositions">Destination span for global joint positions.</param>
    /// <param name="globalRotations">Destination span for global joint rotations.</param>
    public void ComputeGlobalPose(
        AibouSkeleton skeleton,
        Span<Vector3> globalPositions,
        Span<Quaternion> globalRotations)
    {
        SkeletonJoint[] joints = skeleton.Joints;
        int count = System.Math.Min(JointCount, System.Math.Min(joints.Length, System.Math.Min(globalPositions.Length, globalRotations.Length)));

        for (int i = 0; i < count; i++)
        {
            int parent = joints[i].ParentIndex;
            Quaternion localRot = NormalizeOrIdentity(LocalRotations[i]);
            if (parent >= 0 && parent < i)
            {
                Quaternion parentRot = globalRotations[parent];
                globalRotations[i] = NormalizeOrIdentity(parentRot * localRot);
                globalPositions[i] = globalPositions[parent] + Vector3.Transform(LocalPositions[i] * LocalScales[parent], parentRot);
            }
            else
            {
                globalRotations[i] = localRot;
                globalPositions[i] = LocalPositions[i];
            }
        }
    }

    internal static Quaternion NormalizeOrIdentity(Quaternion q)
    {
        float lenSq = q.LengthSquared();
        if (lenSq <= 1e-12f || !float.IsFinite(lenSq))
        {
            return Quaternion.Identity;
        }

        return Quaternion.Normalize(q);
    }
}
