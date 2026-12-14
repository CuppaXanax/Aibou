using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Content.Assets;

namespace Aibou.Animation.Humanoid;

/// <summary>
/// Maps canonical <see cref="HumanoidBone"/> identifiers to skeleton joint indices and caches bind-pose global rotations
/// and hips height for proportion-independent VRMA retargeting.
/// </summary>
public sealed class HumanoidAvatarMap
{
    /// <summary>Total number of canonical <see cref="HumanoidBone"/> entries.</summary>
    public const int BoneCount = 22;

    private readonly int[] _boneToJoint = new int[BoneCount];
    private readonly Quaternion[] _bindLocalRotations = new Quaternion[BoneCount];
    private readonly Quaternion[] _bindParentGlobalRotations = new Quaternion[BoneCount];
    private readonly Quaternion[] _bindGlobalRotations = new Quaternion[BoneCount];

    /// <summary>Gets the model-space vertical height of the hips bone in the bind pose.</summary>
    public float HipsHeight { get; private set; } = 1f;

    /// <summary>Gets the local-space bind position of the hips bone.</summary>
    public Vector3 BindHipsPosition { get; private set; }

    /// <summary>Initializes an empty <see cref="HumanoidAvatarMap"/> with all bones unmapped.</summary>
    public HumanoidAvatarMap()
    {
        Array.Fill(_boneToJoint, -1);
        Array.Fill(_bindLocalRotations, Quaternion.Identity);
        Array.Fill(_bindParentGlobalRotations, Quaternion.Identity);
        Array.Fill(_bindGlobalRotations, Quaternion.Identity);
    }

    /// <summary>
    /// Builds a <see cref="HumanoidAvatarMap"/> automatically from <paramref name="skeleton"/> using
    /// <see cref="SkeletonJoint.HumanoidBoneName"/> (with case-insensitive fallback to <see cref="SkeletonJoint.Name"/>)
    /// and captures bind-pose global rotations and hips height.
    /// </summary>
    /// <param name="skeleton">Skeleton to inspect.</param>
    /// <returns>A populated <see cref="HumanoidAvatarMap"/>.</returns>
    public static HumanoidAvatarMap BuildFromSkeleton(AibouSkeleton skeleton)
    {
        var map = new HumanoidAvatarMap();
        SkeletonJoint[] joints = skeleton.Joints;

        for (int i = 0; i < joints.Length; i++)
        {
            string? candidate = !string.IsNullOrWhiteSpace(joints[i].HumanoidBoneName)
                ? joints[i].HumanoidBoneName
                : joints[i].Name;

            if (TryParseHumanoidBone(candidate, out HumanoidBone bone) && map._boneToJoint[(int)bone] < 0)
            {
                map._boneToJoint[(int)bone] = i;
            }
        }

        map.CaptureBindPose(skeleton);
        return map;
    }

    /// <summary>Manually maps a <see cref="HumanoidBone"/> to a skeleton joint index (or <c>-1</c> to unmap).</summary>
    /// <param name="bone">Humanoid bone identifier.</param>
    /// <param name="jointIndex">Skeleton joint index, or <c>-1</c> to clear the mapping.</param>
    public void SetBone(HumanoidBone bone, int jointIndex)
    {
        int slot = (int)bone;
        if ((uint)slot >= BoneCount)
            return;

        _boneToJoint[slot] = jointIndex;
    }

    /// <summary>Gets the mapped skeleton joint index for <paramref name="bone"/>, or <c>-1</c> if unmapped.</summary>
    /// <param name="bone">Humanoid bone identifier.</param>
    /// <returns>The mapped joint index, or <c>-1</c>.</returns>
    public int GetJointIndex(HumanoidBone bone)
    {
        int slot = (int)bone;
        return (uint)slot < BoneCount ? _boneToJoint[slot] : -1;
    }

    /// <summary>Attempts to retrieve the mapped skeleton joint index for <paramref name="bone"/>.</summary>
    /// <param name="bone">Humanoid bone identifier.</param>
    /// <param name="jointIndex">Output joint index when mapped.</param>
    /// <returns><see langword="true"/> if mapped to a valid non-negative joint index; otherwise <see langword="false"/>.</returns>
    public bool TryGetJointIndex(HumanoidBone bone, out int jointIndex)
    {
        jointIndex = GetJointIndex(bone);
        return jointIndex >= 0;
    }

    /// <summary>
    /// Captures bind-pose local/global rotations and hips height from <paramref name="skeleton"/> for all currently mapped bones.
    /// </summary>
    /// <param name="skeleton">Skeleton providing bind-pose hierarchy and rest local transforms.</param>
    public void CaptureBindPose(AibouSkeleton skeleton)
    {
        int jointCount = skeleton.Joints.Length;
        if (jointCount == 0)
            return;

        var bindPose = new SkeletonPose(skeleton);
        Vector3[] globalPositions = new Vector3[jointCount];
        Quaternion[] globalRotations = new Quaternion[jointCount];
        bindPose.ComputeGlobalPose(skeleton, globalPositions, globalRotations);

        for (int b = 0; b < BoneCount; b++)
        {
            int jointIdx = _boneToJoint[b];
            if ((uint)jointIdx >= (uint)jointCount)
            {
                _bindLocalRotations[b] = Quaternion.Identity;
                _bindParentGlobalRotations[b] = Quaternion.Identity;
                _bindGlobalRotations[b] = Quaternion.Identity;
                continue;
            }

            int parentIdx = skeleton.Joints[jointIdx].ParentIndex;
            _bindLocalRotations[b] = SkeletonPose.NormalizeOrIdentity(bindPose.LocalRotations[jointIdx]);
            _bindParentGlobalRotations[b] = (parentIdx >= 0 && parentIdx < jointCount)
                ? SkeletonPose.NormalizeOrIdentity(globalRotations[parentIdx])
                : Quaternion.Identity;
            _bindGlobalRotations[b] = SkeletonPose.NormalizeOrIdentity(globalRotations[jointIdx]);
        }

        int hipsIdx = _boneToJoint[(int)HumanoidBone.Hips];
        if ((uint)hipsIdx < (uint)jointCount)
        {
            BindHipsPosition = bindPose.LocalPositions[hipsIdx];
            float height = globalPositions[hipsIdx].Y;
            HipsHeight = height > 1e-4f ? height : 1f;
        }
        else
        {
            BindHipsPosition = Vector3.Zero;
            HipsHeight = 1f;
        }
    }

    internal Quaternion GetBindLocalRotation(int boneSlot) => _bindLocalRotations[boneSlot];
    internal Quaternion GetBindParentGlobalRotation(int boneSlot) => _bindParentGlobalRotations[boneSlot];
    internal Quaternion GetBindGlobalRotation(int boneSlot) => _bindGlobalRotations[boneSlot];

    private static bool TryParseHumanoidBone(string? name, out HumanoidBone bone)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            bone = default;
            return false;
        }

        return Enum.TryParse(name, ignoreCase: true, out bone);
    }
}
