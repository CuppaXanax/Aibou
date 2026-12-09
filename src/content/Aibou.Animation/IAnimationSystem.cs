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
    void SetMorphWeightOverride(DeformationHandle handle, int morphIndex, float weight);
    void ClearMorphOverrides(DeformationHandle handle);
    int ActiveInstanceCount { get; }
}
