using System.Numerics;

namespace Aibou.Animation.Blending;

/// <summary>
/// Evaluates a 2D Cartesian inverse-distance-weighted blend space (such as strafe X by forward Z) without steady-state allocations.
/// </summary>
public sealed class BlendTree2D
{
    private readonly BlendTree2DNode[] _nodes;

    /// <summary>Gets the number of nodes in this 2D blend tree.</summary>
    public int NodeCount => _nodes.Length;

    /// <summary>Gets the sample nodes in this 2D blend tree.</summary>
    public ReadOnlySpan<BlendTree2DNode> Nodes => _nodes;

    /// <summary>Initializes a new <see cref="BlendTree2D"/> from <paramref name="nodes"/>.</summary>
    /// <param name="nodes">One or more 2D blend nodes.</param>
    public BlendTree2D(ReadOnlySpan<BlendTree2DNode> nodes)
    {
        if (nodes.IsEmpty)
        {
            throw new ArgumentException("BlendTree2D requires at least one node.", nameof(nodes));
        }

        _nodes = nodes.ToArray();
    }

    /// <summary>
    /// Computes normalized inverse-distance weights for every node at <paramref name="parameter"/> into <paramref name="weights"/>
    /// without heap allocations.
    /// </summary>
    /// <param name="parameter">2D blend parameter coordinate.</param>
    /// <param name="weights">Destination span with length at least <see cref="NodeCount"/>.</param>
    public void ComputeWeights(Vector2 parameter, Span<float> weights)
    {
        if (weights.Length < _nodes.Length)
        {
            throw new ArgumentException("Destination weights span is smaller than NodeCount.", nameof(weights));
        }

        if (_nodes.Length == 1)
        {
            weights[0] = 1f;
            return;
        }

        // Check for exact sample match first to avoid division by zero.
        for (int i = 0; i < _nodes.Length; i++)
        {
            float distSq = Vector2.DistanceSquared(parameter, _nodes[i].Position);
            if (distSq <= 1e-10f)
            {
                weights[.._nodes.Length].Clear();
                weights[i] = 1f;
                return;
            }
        }

        float sum = 0f;
        for (int i = 0; i < _nodes.Length; i++)
        {
            float distSq = Vector2.DistanceSquared(parameter, _nodes[i].Position);
            float w = 1f / distSq;
            weights[i] = w;
            sum += w;
        }

        float invSum = sum > 0f ? 1f / sum : 0f;
        for (int i = 0; i < _nodes.Length; i++)
        {
            weights[i] *= invSum;
        }
    }

    /// <summary>
    /// Evaluates the blended 2D pose at <paramref name="parameter"/> into <paramref name="dst"/> using caller-supplied
    /// <paramref name="scratchWeights"/> without heap allocations.
    /// </summary>
    /// <param name="parameter">2D blend parameter coordinate.</param>
    /// <param name="poses">Input poses indexed by <see cref="BlendTree2DNode.ClipIndex"/>.</param>
    /// <param name="scratchWeights">Caller-owned scratch buffer of length at least <see cref="NodeCount"/>.</param>
    /// <param name="dst">Destination pose receiving the blended output.</param>
    public void EvaluatePose(
        Vector2 parameter,
        ReadOnlySpan<SkeletonPose> poses,
        Span<float> scratchWeights,
        SkeletonPose dst)
    {
        ComputeWeights(parameter, scratchWeights);

        int jointCount = dst.JointCount;
        Vector3[] dstPos = dst.LocalPositions;
        Quaternion[] dstRot = dst.LocalRotations;
        Vector3[] dstScale = dst.LocalScales;

        for (int j = 0; j < jointCount; j++)
        {
            Vector3 accumPos = Vector3.Zero;
            Vector3 accumScale = Vector3.Zero;
            Quaternion accumRot = default;
            Quaternion referenceRot = Quaternion.Identity;
            bool hasRef = false;

            for (int n = 0; n < _nodes.Length; n++)
            {
                float w = scratchWeights[n];
                if (w <= 1e-6f)
                {
                    continue;
                }

                int clipIndex = _nodes[n].ClipIndex;
                if ((uint)clipIndex >= (uint)poses.Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(poses), "BlendTree2D clip index exceeds the supplied pose span.");
                }

                SkeletonPose pose = poses[clipIndex];
                accumPos += pose.LocalPositions[j] * w;
                accumScale += pose.LocalScales[j] * w;

                Quaternion q = SkeletonPose.NormalizeOrIdentity(pose.LocalRotations[j]);
                if (!hasRef)
                {
                    referenceRot = q;
                    hasRef = true;
                }
                else if (Quaternion.Dot(referenceRot, q) < 0f)
                {
                    q = -q;
                }

                accumRot = new Quaternion(
                    accumRot.X + (q.X * w),
                    accumRot.Y + (q.Y * w),
                    accumRot.Z + (q.Z * w),
                    accumRot.W + (q.W * w));
            }

            dstPos[j] = accumPos;
            dstScale[j] = accumScale;
            dstRot[j] = hasRef ? SkeletonPose.NormalizeOrIdentity(accumRot) : Quaternion.Identity;
        }
    }
}
