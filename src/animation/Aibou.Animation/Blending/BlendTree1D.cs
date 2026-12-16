namespace Aibou.Animation.Blending;

/// <summary>
/// Evaluates a sorted 1D threshold blend space (such as Idle to Walk to Run by speed) without steady-state allocations.
/// </summary>
public sealed class BlendTree1D
{
    private readonly BlendTree1DNode[] _nodes;

    /// <summary>Gets the number of nodes in this blend tree.</summary>
    public int NodeCount => _nodes.Length;

    /// <summary>Gets the sorted blend nodes.</summary>
    public ReadOnlySpan<BlendTree1DNode> Nodes => _nodes;

    /// <summary>Initializes a new <see cref="BlendTree1D"/> by copying and sorting <paramref name="nodes"/> by threshold.</summary>
    /// <param name="nodes">One or more blend nodes.</param>
    public BlendTree1D(ReadOnlySpan<BlendTree1DNode> nodes)
    {
        if (nodes.IsEmpty)
        {
            throw new ArgumentException("BlendTree1D requires at least one node.", nameof(nodes));
        }

        _nodes = nodes.ToArray();
        Array.Sort(_nodes, static (a, b) => a.Threshold.CompareTo(b.Threshold));
    }

    /// <summary>
    /// Evaluates the two bracketing clip indices and interpolation weight for <paramref name="parameter"/> without heap allocations.
    /// </summary>
    /// <param name="parameter">Current scalar blend parameter.</param>
    /// <param name="indexA">Clip index of the lower bracketing node.</param>
    /// <param name="indexB">Clip index of the upper bracketing node.</param>
    /// <param name="weightB">Interpolation weight in <c>[0, 1]</c> toward <paramref name="indexB"/>.</param>
    public void Evaluate(float parameter, out int indexA, out int indexB, out float weightB)
    {
        if (_nodes.Length == 1 || parameter <= _nodes[0].Threshold)
        {
            indexA = _nodes[0].ClipIndex;
            indexB = _nodes[0].ClipIndex;
            weightB = 0f;
            return;
        }

        int last = _nodes.Length - 1;
        if (parameter >= _nodes[last].Threshold)
        {
            indexA = _nodes[last].ClipIndex;
            indexB = _nodes[last].ClipIndex;
            weightB = 0f;
            return;
        }

        for (int i = 0; i < last; i++)
        {
            float t0 = _nodes[i].Threshold;
            float t1 = _nodes[i + 1].Threshold;
            if (parameter >= t0 && parameter <= t1)
            {
                indexA = _nodes[i].ClipIndex;
                indexB = _nodes[i + 1].ClipIndex;
                float span = t1 - t0;
                weightB = span > 1e-6f ? System.Math.Clamp((parameter - t0) / span, 0f, 1f) : 0f;
                return;
            }
        }

        indexA = _nodes[last].ClipIndex;
        indexB = _nodes[last].ClipIndex;
        weightB = 0f;
    }

    /// <summary>
    /// Evaluates the blended pose for <paramref name="parameter"/> directly into <paramref name="dst"/> without heap allocations.
    /// </summary>
    /// <param name="parameter">Current scalar blend parameter.</param>
    /// <param name="poses">Input poses indexed by <see cref="BlendTree1DNode.ClipIndex"/>.</param>
    /// <param name="dst">Destination pose receiving the blended result.</param>
    public void EvaluatePose(float parameter, ReadOnlySpan<SkeletonPose> poses, SkeletonPose dst)
    {
        Evaluate(parameter, out int indexA, out int indexB, out float weightB);
        if ((uint)indexA >= (uint)poses.Length || (uint)indexB >= (uint)poses.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(poses), "BlendTree1D clip index exceeds the supplied pose span.");
        }

        if (indexA == indexB || weightB <= 0f)
        {
            dst.CopyFrom(poses[indexA]);
            return;
        }

        PoseBlender.BlendOverride(poses[indexA], poses[indexB], weightB, dst);
    }
}
