using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Abstractions;

/// <summary>
/// Zero-allocation read-only snapshot of evaluated deformation state for a single frame.
/// Carries both current and previous frame poses to support temporal rendering and motion vectors.
/// </summary>
public readonly ref struct DeformationFrameData
{
    public readonly ReadOnlySpan<Matrix4x4> CurrentBoneMatrices;
    public readonly ReadOnlySpan<Matrix4x4> PreviousBoneMatrices;
    public readonly ReadOnlySpan<float> CurrentMorphWeights;
    public readonly ReadOnlySpan<float> PreviousMorphWeights;
    public readonly BoundingSphere LocalBounds;
    public readonly ulong PoseVersion;

    public DeformationFrameData(
        ReadOnlySpan<Matrix4x4> currentBones,
        ReadOnlySpan<Matrix4x4> previousBones,
        ReadOnlySpan<float> currentMorphs,
        ReadOnlySpan<float> previousMorphs,
        BoundingSphere localBounds,
        ulong poseVersion)
    {
        CurrentBoneMatrices = currentBones;
        PreviousBoneMatrices = previousBones;
        CurrentMorphWeights = currentMorphs;
        PreviousMorphWeights = previousMorphs;
        LocalBounds = localBounds;
        PoseVersion = poseVersion;
    }
}
