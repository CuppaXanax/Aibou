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

    /// <summary>
    /// Builds a <see cref="HumanoidAvatarMap"/> from a skeleton following Unreal Engine Mannequin / Manny / Quinn
    /// naming conventions (<c>pelvis</c>, <c>spine_01..03</c>, <c>neck_01</c>, <c>clavicle_l/r</c>,
    /// <c>upperarm_l/r</c>, <c>lowerarm_l/r</c>, <c>hand_l/r</c>, <c>thigh_l/r</c>, <c>calf_l/r</c>,
    /// <c>foot_l/r</c>, <c>ball_l/r</c>).
    /// </summary>
    /// <param name="skeleton">Skeleton to inspect.</param>
    /// <returns>A populated <see cref="HumanoidAvatarMap"/> with captured bind pose.</returns>
    public static HumanoidAvatarMap FromUnrealMannequin(AibouSkeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);

        var map = new HumanoidAvatarMap();
        SkeletonJoint[] joints = skeleton.Joints;

        for (int i = 0; i < joints.Length; i++)
        {
            if (TryMapUnrealMannequinBone(joints[i].Name, out HumanoidBone bone) && map._boneToJoint[(int)bone] < 0)
            {
                map._boneToJoint[(int)bone] = i;
            }
        }

        map.CaptureBindPose(skeleton);
        return map;
    }

    /// <summary>
    /// Builds a <see cref="HumanoidAvatarMap"/> from a skeleton following Mixamo naming conventions
    /// (<c>mixamorig:Hips</c>, <c>mixamorig:Spine</c>, <c>mixamorig:LeftArm</c>, etc., with or without
    /// the <c>mixamorig:</c> prefix).
    /// </summary>
    /// <param name="skeleton">Skeleton to inspect.</param>
    /// <returns>A populated <see cref="HumanoidAvatarMap"/> with captured bind pose.</returns>
    public static HumanoidAvatarMap FromMixamo(AibouSkeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);

        var map = new HumanoidAvatarMap();
        SkeletonJoint[] joints = skeleton.Joints;

        for (int i = 0; i < joints.Length; i++)
        {
            if (TryMapMixamoBone(joints[i].Name, out HumanoidBone bone) && map._boneToJoint[(int)bone] < 0)
            {
                map._boneToJoint[(int)bone] = i;
            }
        }

        map.CaptureBindPose(skeleton);
        return map;
    }

    /// <summary>
    /// Builds a <see cref="HumanoidAvatarMap"/> from a skeleton following common Unity Humanoid / VRM
    /// standard bone names (case-insensitive, with <see cref="SkeletonJoint.HumanoidBoneName"/> priority).
    /// </summary>
    /// <param name="skeleton">Skeleton to inspect.</param>
    /// <returns>A populated <see cref="HumanoidAvatarMap"/> with captured bind pose.</returns>
    public static HumanoidAvatarMap FromUnityHumanoid(AibouSkeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);

        var map = new HumanoidAvatarMap();
        SkeletonJoint[] joints = skeleton.Joints;

        for (int i = 0; i < joints.Length; i++)
        {
            string? candidate = !string.IsNullOrWhiteSpace(joints[i].HumanoidBoneName)
                ? joints[i].HumanoidBoneName
                : joints[i].Name;

            if (TryMapUnityHumanoidBone(candidate, out HumanoidBone bone) && map._boneToJoint[(int)bone] < 0)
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
        {
            return;
        }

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
        {
            return;
        }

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

    private static bool TryMapUnrealMannequinBone(string? name, out HumanoidBone bone)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            bone = default;
            return false;
        }

        string key = name.Trim().ToUpperInvariant();
        switch (key)
        {
            case "PELVIS":
                bone = HumanoidBone.Hips;
                return true;
            case "SPINE_01":
                bone = HumanoidBone.Spine;
                return true;
            case "SPINE_02":
                bone = HumanoidBone.Chest;
                return true;
            case "SPINE_03":
                bone = HumanoidBone.UpperChest;
                return true;
            case "NECK_01":
                bone = HumanoidBone.Neck;
                return true;
            case "HEAD":
                bone = HumanoidBone.Head;
                return true;
            case "CLAVICLE_L":
                bone = HumanoidBone.LeftShoulder;
                return true;
            case "UPPERARM_L":
                bone = HumanoidBone.LeftUpperArm;
                return true;
            case "LOWERARM_L":
                bone = HumanoidBone.LeftLowerArm;
                return true;
            case "HAND_L":
                bone = HumanoidBone.LeftHand;
                return true;
            case "CLAVICLE_R":
                bone = HumanoidBone.RightShoulder;
                return true;
            case "UPPERARM_R":
                bone = HumanoidBone.RightUpperArm;
                return true;
            case "LOWERARM_R":
                bone = HumanoidBone.RightLowerArm;
                return true;
            case "HAND_R":
                bone = HumanoidBone.RightHand;
                return true;
            case "THIGH_L":
                bone = HumanoidBone.LeftUpperLeg;
                return true;
            case "CALF_L":
                bone = HumanoidBone.LeftLowerLeg;
                return true;
            case "FOOT_L":
                bone = HumanoidBone.LeftFoot;
                return true;
            case "BALL_L":
                bone = HumanoidBone.LeftToes;
                return true;
            case "THIGH_R":
                bone = HumanoidBone.RightUpperLeg;
                return true;
            case "CALF_R":
                bone = HumanoidBone.RightLowerLeg;
                return true;
            case "FOOT_R":
                bone = HumanoidBone.RightFoot;
                return true;
            case "BALL_R":
                bone = HumanoidBone.RightToes;
                return true;
            default:
                bone = default;
                return false;
        }
    }

    private static bool TryMapMixamoBone(string? name, out HumanoidBone bone)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            bone = default;
            return false;
        }

        ReadOnlySpan<char> span = name.AsSpan().Trim();
        int colonIdx = span.LastIndexOf(':');
        if (colonIdx >= 0 && colonIdx + 1 < span.Length)
        {
            span = span[(colonIdx + 1)..];
        }
        else if (span.StartsWith("mixamorig_", StringComparison.OrdinalIgnoreCase))
        {
            span = span["mixamorig_".Length..];
        }

        string key = span.ToString().ToUpperInvariant();
        switch (key)
        {
            case "HIPS":
                bone = HumanoidBone.Hips;
                return true;
            case "SPINE":
                bone = HumanoidBone.Spine;
                return true;
            case "SPINE1":
                bone = HumanoidBone.Chest;
                return true;
            case "SPINE2":
                bone = HumanoidBone.UpperChest;
                return true;
            case "NECK":
                bone = HumanoidBone.Neck;
                return true;
            case "HEAD":
                bone = HumanoidBone.Head;
                return true;
            case "LEFTSHOULDER":
                bone = HumanoidBone.LeftShoulder;
                return true;
            case "LEFTARM":
                bone = HumanoidBone.LeftUpperArm;
                return true;
            case "LEFTFOREARM":
                bone = HumanoidBone.LeftLowerArm;
                return true;
            case "LEFTHAND":
                bone = HumanoidBone.LeftHand;
                return true;
            case "RIGHTSHOULDER":
                bone = HumanoidBone.RightShoulder;
                return true;
            case "RIGHTARM":
                bone = HumanoidBone.RightUpperArm;
                return true;
            case "RIGHTFOREARM":
                bone = HumanoidBone.RightLowerArm;
                return true;
            case "RIGHTHAND":
                bone = HumanoidBone.RightHand;
                return true;
            case "LEFTUPLEG":
                bone = HumanoidBone.LeftUpperLeg;
                return true;
            case "LEFTLEG":
                bone = HumanoidBone.LeftLowerLeg;
                return true;
            case "LEFTFOOT":
                bone = HumanoidBone.LeftFoot;
                return true;
            case "LEFTTOEBASE":
                bone = HumanoidBone.LeftToes;
                return true;
            case "RIGHTUPLEG":
                bone = HumanoidBone.RightUpperLeg;
                return true;
            case "RIGHTLEG":
                bone = HumanoidBone.RightLowerLeg;
                return true;
            case "RIGHTFOOT":
                bone = HumanoidBone.RightFoot;
                return true;
            case "RIGHTTOEBASE":
                bone = HumanoidBone.RightToes;
                return true;
            default:
                bone = default;
                return false;
        }
    }

    private static bool TryMapUnityHumanoidBone(string? name, out HumanoidBone bone)
    {
        if (TryParseHumanoidBone(name, out bone))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            bone = default;
            return false;
        }

        string key = name.Trim().Replace("_", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (Enum.TryParse(key, ignoreCase: true, out bone))
        {
            return true;
        }

        switch (key)
        {
            case "PELVIS":
                bone = HumanoidBone.Hips;
                return true;
            case "SHOULDERL":
            case "LSHOULDER":
            case "LEFTCLAVICLE":
                bone = HumanoidBone.LeftShoulder;
                return true;
            case "UPPERARML":
            case "LUPPERARM":
            case "LEFTARM":
                bone = HumanoidBone.LeftUpperArm;
                return true;
            case "LOWERARML":
            case "LLOWERARM":
            case "LEFTFOREARM":
            case "LEFTELBOW":
                bone = HumanoidBone.LeftLowerArm;
                return true;
            case "HANDL":
            case "LHAND":
            case "LEFTWRIST":
                bone = HumanoidBone.LeftHand;
                return true;
            case "SHOULDERR":
            case "RSHOULDER":
            case "RIGHTCLAVICLE":
                bone = HumanoidBone.RightShoulder;
                return true;
            case "UPPERARMR":
            case "RUPPERARM":
            case "RIGHTARM":
                bone = HumanoidBone.RightUpperArm;
                return true;
            case "LOWERARMR":
            case "RLOWERARM":
            case "RIGHTFOREARM":
            case "RIGHTELBOW":
                bone = HumanoidBone.RightLowerArm;
                return true;
            case "HANDR":
            case "RHAND":
            case "RIGHTWRIST":
                bone = HumanoidBone.RightHand;
                return true;
            case "UPPERLEGL":
            case "LUPPERLEG":
            case "LEFTTHIGH":
            case "LEFTUPLEG":
                bone = HumanoidBone.LeftUpperLeg;
                return true;
            case "LOWERLEGL":
            case "LLOWERLEG":
            case "LEFTSHIN":
            case "LEFTCALF":
            case "LEFTKNEE":
            case "LEFTLEG":
                bone = HumanoidBone.LeftLowerLeg;
                return true;
            case "FOOTL":
            case "LFOOT":
            case "LEFTANKLE":
                bone = HumanoidBone.LeftFoot;
                return true;
            case "LEFTTOE":
            case "TOESL":
            case "TOEL":
            case "LTOE":
            case "LEFTTOEBASE":
                bone = HumanoidBone.LeftToes;
                return true;
            case "UPPERLEGR":
            case "RUPPERLEG":
            case "RIGHTTHIGH":
            case "RIGHTUPLEG":
                bone = HumanoidBone.RightUpperLeg;
                return true;
            case "LOWERLEGR":
            case "RLOWERLEG":
            case "RIGHTSHIN":
            case "RIGHTCALF":
            case "RIGHTKNEE":
            case "RIGHTLEG":
                bone = HumanoidBone.RightLowerLeg;
                return true;
            case "FOOTR":
            case "RFOOT":
            case "RIGHTANKLE":
                bone = HumanoidBone.RightFoot;
                return true;
            case "RIGHTTOE":
            case "TOESR":
            case "TOER":
            case "RTOE":
            case "RIGHTTOEBASE":
                bone = HumanoidBone.RightToes;
                return true;
            default:
                bone = default;
                return false;
        }
    }
}
