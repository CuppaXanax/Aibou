using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Core.Deformation;

/// <summary>
/// Zero-allocation read-only snapshot of evaluated deformation state for a single frame.
/// Carries both current and previous frame poses to support temporal rendering and motion vectors.
/// </summary>
public readonly ref struct DeformationFrameData
{
    /// <summary>The current bone matrices.</summary>
    public readonly ReadOnlySpan<Matrix4x4> CurrentBoneMatrices;
    /// <summary>The previous bone matrices.</summary>
    public readonly ReadOnlySpan<Matrix4x4> PreviousBoneMatrices;
    /// <summary>The current morph weights.</summary>
    public readonly ReadOnlySpan<float> CurrentMorphWeights;
    /// <summary>The previous morph weights.</summary>
    public readonly ReadOnlySpan<float> PreviousMorphWeights;
    /// <summary>The local bounds.</summary>
    public readonly BoundingSphere LocalBounds;
    /// <summary>The pose version.</summary>
    public readonly ulong PoseVersion;
    /// <summary>Shared bone palette owner, or none when this deformation owns its bones.</summary>
    public readonly DeformationHandle SharedPose;

    /// <summary>Initializes a new instance of <see cref="DeformationFrameData"/>.</summary>
    public DeformationFrameData(
        ReadOnlySpan<Matrix4x4> currentBones,
        ReadOnlySpan<Matrix4x4> previousBones,
        ReadOnlySpan<float> currentMorphs,
        ReadOnlySpan<float> previousMorphs,
        BoundingSphere localBounds,
        ulong poseVersion)
        : this(currentBones, previousBones, currentMorphs, previousMorphs, localBounds, poseVersion, default)
    {
    }

    /// <summary>Initializes a deformation sharing a bone palette with another instance.</summary>
    public DeformationFrameData(
        ReadOnlySpan<Matrix4x4> currentBones,
        ReadOnlySpan<Matrix4x4> previousBones,
        ReadOnlySpan<float> currentMorphs,
        ReadOnlySpan<float> previousMorphs,
        BoundingSphere localBounds,
        ulong poseVersion,
        DeformationHandle sharedPose)
    {
        CurrentBoneMatrices = currentBones;
        PreviousBoneMatrices = previousBones;
        CurrentMorphWeights = currentMorphs;
        PreviousMorphWeights = previousMorphs;
        LocalBounds = localBounds;
        PoseVersion = poseVersion;
        SharedPose = sharedPose;
    }
}
