using Aibou.Content.Assets;

namespace Aibou.Animation.Blending;

/// <summary>
/// Stores per-joint blend weights in <c>[0, 1]</c> for partial-body layering and additive masking.
/// </summary>
public sealed class BoneMask
{
    private readonly float[] _weights;

    /// <summary>Gets the number of joints represented by this mask.</summary>
    public int JointCount => _weights.Length;

    /// <summary>Gets a read-only view of the per-joint weights.</summary>
    public ReadOnlySpan<float> Weights => _weights;

    /// <summary>Initializes a new <see cref="BoneMask"/> with all weights set to <paramref name="defaultWeight"/>.</summary>
    /// <param name="jointCount">Number of joints in the mask.</param>
    /// <param name="defaultWeight">Initial weight clamped to <c>[0, 1]</c>.</param>
    public BoneMask(int jointCount, float defaultWeight = 1f)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(jointCount);

        _weights = new float[jointCount];
        SetAll(defaultWeight);
    }

    /// <summary>Gets the weight for <paramref name="jointIndex"/>, or <c>1</c> if out of range.</summary>
    /// <param name="jointIndex">Joint index to query.</param>
    /// <returns>The clamped weight in <c>[0, 1]</c>.</returns>
    public float GetWeight(int jointIndex)
    {
        if ((uint)jointIndex >= (uint)_weights.Length)
        {
            return 1f;
        }

        return _weights[jointIndex];
    }

    /// <summary>Sets the weight for a single joint, clamped to <c>[0, 1]</c>.</summary>
    /// <param name="jointIndex">Joint index to update.</param>
    /// <param name="weight">Weight in <c>[0, 1]</c>.</param>
    public void SetWeight(int jointIndex, float weight)
    {
        if ((uint)jointIndex >= (uint)_weights.Length)
        {
            return;
        }

        _weights[jointIndex] = System.Math.Clamp(weight, 0f, 1f);
    }

    /// <summary>Sets every joint weight in this mask to <paramref name="weight"/>, clamped to <c>[0, 1]</c>.</summary>
    /// <param name="weight">Weight in <c>[0, 1]</c>.</param>
    public void SetAll(float weight)
    {
        float clamped = System.Math.Clamp(weight, 0f, 1f);
        Array.Fill(_weights, clamped);
    }

    /// <summary>
    /// Sets the weight for <paramref name="rootJoint"/> and every descendant joint in <paramref name="skeleton"/>
    /// without heap allocations.
    /// </summary>
    /// <param name="skeleton">Skeleton defining the parent-child hierarchy.</param>
    /// <param name="rootJoint">Root joint index of the subtree.</param>
    /// <param name="weight">Weight in <c>[0, 1]</c> to apply to the subtree.</param>
    public void SetSubtreeWeight(AibouSkeleton skeleton, int rootJoint, float weight)
    {
        SkeletonJoint[] joints = skeleton.Joints;
        int count = System.Math.Min(_weights.Length, joints.Length);
        if ((uint)rootJoint >= (uint)count)
        {
            return;
        }

        float clamped = System.Math.Clamp(weight, 0f, 1f);
        _weights[rootJoint] = clamped;

        for (int i = 0; i < count; i++)
        {
            if (i == rootJoint)
            {
                continue;
            }

            int cursor = joints[i].ParentIndex;
            int guard = 0;
            while (cursor >= 0 && cursor < count && guard < count)
            {
                if (cursor == rootJoint)
                {
                    _weights[i] = clamped;
                    break;
                }

                cursor = joints[cursor].ParentIndex;
                guard++;
            }
        }
    }
}
