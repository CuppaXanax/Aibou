using System.Numerics;
using Aibou.Animation.Blending;

namespace Aibou.Animation.Humanoid;

/// <summary>
/// Retargets humanoid poses between rigs of different proportions and rest orientations using
/// VRM 1.0 / VRMA canonical bind-pose delta rotation transfer and hips-height-ratio root translation scaling
/// with zero steady-state allocations.
/// </summary>
public sealed class VrmaRetargeter
{
    private readonly HumanoidAvatarMap _sourceMap;
    private readonly HumanoidAvatarMap _targetMap;
    private readonly RolePoseTransfer? _transfer;

    /// <summary>Gets the target-to-source hips height scale factor applied to root translation.</summary>
    public float HipsScaleRatio { get; }

    /// <summary>Initializes a new <see cref="VrmaRetargeter"/> between <paramref name="sourceMap"/> and <paramref name="targetMap"/>.</summary>
    /// <param name="sourceMap">Avatar map describing the source rig or VRMA animation skeleton.</param>
    /// <param name="targetMap">Avatar map describing the destination avatar skeleton.</param>
    public VrmaRetargeter(HumanoidAvatarMap sourceMap, HumanoidAvatarMap targetMap)
    {
        _sourceMap = sourceMap;
        _targetMap = targetMap;
        HipsScaleRatio = sourceMap.HipsHeight > 1e-5f
            ? targetMap.HipsHeight / sourceMap.HipsHeight
            : 1f;
    }

    /// <summary>
    /// Transfers all common roles in model space, including animated unmapped ancestors.
    /// Hips and Root motion scale with hips height; custom profiles also transfer per-role
    /// translations in bind axes. Use one instance per concurrently evaluated pose pair.
    /// </summary>
    public VrmaRetargeter(SkeletonRoleProfile source, SkeletonRoleProfile target)
        : this(source.HumanoidMap, target.HumanoidMap)
    {
        _transfer = new RolePoseTransfer(source, target);
    }

    /// <summary>
    /// Retargets all mapped humanoid bone rotations and scaled hips translation from <paramref name="sourcePose"/>
    /// onto <paramref name="targetPose"/> without heap allocations.
    /// </summary>
    /// <param name="sourcePose">Evaluated source humanoid pose.</param>
    /// <param name="targetPose">Destination humanoid pose modified in place.</param>
    public void Retarget(SkeletonPose sourcePose, SkeletonPose targetPose)
    {
        if (_transfer is not null)
        {
            _transfer.Apply(sourcePose, targetPose, HipsScaleRatio);
            return;
        }

        Quaternion[] srcRots = sourcePose.LocalRotations;
        Quaternion[] tgtRots = targetPose.LocalRotations;

        for (int slot = 0; slot < HumanoidAvatarMap.BoneCount; slot++)
        {
            var bone = (HumanoidBone)slot;
            int srcIdx = _sourceMap.GetJointIndex(bone);
            int tgtIdx = _targetMap.GetJointIndex(bone);

            if ((uint)srcIdx >= (uint)srcRots.Length || (uint)tgtIdx >= (uint)tgtRots.Length)
            {
                continue;
            }

            Quaternion srcLocal = SkeletonPose.NormalizeOrIdentity(srcRots[srcIdx]);
            Quaternion srcBindLocal = _sourceMap.GetBindLocalRotation(slot);
            Quaternion srcBindParentGlobal = _sourceMap.GetBindParentGlobalRotation(slot);

            // Normalized global-space rotation delta from the source bind pose.
            Quaternion deltaGlobal = SkeletonPose.NormalizeOrIdentity(
                srcBindParentGlobal *
                srcLocal *
                Quaternion.Conjugate(srcBindLocal) *
                Quaternion.Conjugate(srcBindParentGlobal));

            Quaternion tgtBindLocal = _targetMap.GetBindLocalRotation(slot);
            Quaternion tgtBindParentGlobal = _targetMap.GetBindParentGlobalRotation(slot);

            // Apply the exact same global delta in the target bone's parent frame.
            Quaternion tgtLocal = SkeletonPose.NormalizeOrIdentity(
                Quaternion.Conjugate(tgtBindParentGlobal) *
                deltaGlobal *
                tgtBindParentGlobal *
                tgtBindLocal);

            tgtRots[tgtIdx] = tgtLocal;
        }

        // Retarget hips translation scaled by the target/source hips height ratio.
        int srcHips = _sourceMap.GetJointIndex(HumanoidBone.Hips);
        int tgtHips = _targetMap.GetJointIndex(HumanoidBone.Hips);
        if ((uint)srcHips < (uint)sourcePose.LocalPositions.Length &&
            (uint)tgtHips < (uint)targetPose.LocalPositions.Length)
        {
            Vector3 srcDeltaPos = sourcePose.LocalPositions[srcHips] - _sourceMap.BindHipsPosition;
            Quaternion frame = Quaternion.Conjugate(_targetMap.GetBindParentGlobalRotation((int)HumanoidBone.Hips)) *
                _sourceMap.GetBindParentGlobalRotation((int)HumanoidBone.Hips);
            targetPose.LocalPositions[tgtHips] = _targetMap.BindHipsPosition + Vector3.Transform(srcDeltaPos, frame) * HipsScaleRatio;
        }
    }
}
