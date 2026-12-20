using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;

namespace Aibou.Animation;

/// <summary>Defines the contract for animation system operations.</summary>
public interface IAnimationSystem : IDeformationProvider
{
    /// <summary>Gets or sets the timing policy used by the animation subsystem.</summary>
    AnimationUpdatePolicy UpdatePolicy { get; set; }
    /// <summary>Creates instance.</summary>
    DeformationHandle CreateInstance(AssetHandle<AibouSkeleton> skeletonHandle, int morphTargetCount = 0, float baseBoundRadius = 1.0f);
    /// <summary>Creates an independent primitive morph stream sharing the pose's bone history. Destroying the pose also destroys its streams.</summary>
    DeformationHandle CreateMorphStream(DeformationHandle pose, int morphTargetCount);
    /// <summary>Destroys instance.</summary>
    void DestroyInstance(DeformationHandle handle);
    /// <summary>Starts the specified animation clip on the target entity.</summary>
    void PlayClip(DeformationHandle handle, AssetHandle<AibouAnimationClip> clipHandle, bool loop = true, float blendDurationSeconds = 0.0f);
    /// <summary>Overrides a primary joint's local pose after animation sampling.</summary>
    void SetJointLocalOverride(DeformationHandle handle, int jointIndex, Aibou.Core.Math.Transform local);
    /// <summary>Clears local pose overrides for a character.</summary>
    void ClearJointLocalOverrides(DeformationHandle handle);
    /// <summary>Sets the morph weight override.</summary>
    void SetMorphWeightOverride(DeformationHandle handle, int morphIndex, float weight);
    /// <summary>Clears morph overrides.</summary>
    void ClearMorphOverrides(DeformationHandle handle);
    /// <summary>Gets the active instance count.</summary>
    int ActiveInstanceCount { get; }
}
