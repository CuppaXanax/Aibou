using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;

namespace Aibou.Animation;

public interface IAnimationSystem : IDeformationProvider
{
    DeformationHandle CreateInstance(AssetHandle<AibouSkeleton> skeletonHandle, int morphTargetCount = 0, float baseBoundRadius = 1.0f);
    void DestroyInstance(DeformationHandle handle);
    void PlayClip(DeformationHandle handle, AssetHandle<AibouAnimationClip> clipHandle, bool loop = true, float blendDurationSeconds = 0.0f);
    /// <summary>Overrides a primary joint's local pose after animation sampling.</summary>
    void SetJointLocalOverride(DeformationHandle handle, int jointIndex, Aibou.Core.Math.Transform local);
    /// <summary>Clears local pose overrides for a character.</summary>
    void ClearJointLocalOverrides(DeformationHandle handle);
    void SetMorphWeightOverride(DeformationHandle handle, int morphIndex, float weight);
    void ClearMorphOverrides(DeformationHandle handle);
    int ActiveInstanceCount { get; }
}
