using System.Numerics;
using Aibou.Animation.Rigging.Nodes;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Modules;

/// <summary>
/// Composable rig module that builds a standard biped control rig featuring a pelvis/COG control,
/// spline spine, FK/IK blendable 2-bone arms and legs with pole controls, forearm twist distribution,
/// head aim control, and backward-solve mappings for clip baking.
/// </summary>
public sealed class BipedRigModule : IRigModule
{
    /// <summary>Control name for the pelvis / center-of-gravity transform.</summary>
    public const string PelvisControlName = "Pelvis_CTRL";

    /// <summary>Control name for the spline spine start transform.</summary>
    public const string SpineStartControlName = "SpineStart_CTRL";

    /// <summary>Control name for the spline spine mid transform.</summary>
    public const string SpineMidControlName = "SpineMid_CTRL";

    /// <summary>Control name for the chest / spline spine end transform.</summary>
    public const string ChestControlName = "Chest_CTRL";

    /// <summary>Control name for the left hand IK target.</summary>
    public const string LeftHandControlName = "LeftHand_IK_CTRL";

    /// <summary>Control name for the left arm pole vector.</summary>
    public const string LeftArmPoleControlName = "LeftArm_Pole_CTRL";

    /// <summary>Float control name for the left arm FK/IK blend weight.</summary>
    public const string LeftArmIKBlendControlName = "LeftArm_IKBlend";

    /// <summary>Control name for the right hand IK target.</summary>
    public const string RightHandControlName = "RightHand_IK_CTRL";

    /// <summary>Control name for the right arm pole vector.</summary>
    public const string RightArmPoleControlName = "RightArm_Pole_CTRL";

    /// <summary>Float control name for the right arm FK/IK blend weight.</summary>
    public const string RightArmIKBlendControlName = "RightArm_IKBlend";

    /// <summary>Control name for the left foot IK target.</summary>
    public const string LeftFootControlName = "LeftFoot_IK_CTRL";

    /// <summary>Control name for the left leg pole vector.</summary>
    public const string LeftLegPoleControlName = "LeftLeg_Pole_CTRL";

    /// <summary>Float control name for the left leg FK/IK blend weight.</summary>
    public const string LeftLegIKBlendControlName = "LeftLeg_IKBlend";

    /// <summary>Control name for the right foot IK target.</summary>
    public const string RightFootControlName = "RightFoot_IK_CTRL";

    /// <summary>Control name for the right leg pole vector.</summary>
    public const string RightLegPoleControlName = "RightLeg_Pole_CTRL";

    /// <summary>Float control name for the right leg FK/IK blend weight.</summary>
    public const string RightLegIKBlendControlName = "RightLeg_IKBlend";

    /// <summary>Control name for the head aim target.</summary>
    public const string HeadAimControlName = "HeadAim_CTRL";

    /// <inheritdoc />
    public string Name { get; init; } = "BipedRig";

    /// <summary>Gets or sets the pelvis / hips bone index.</summary>
    public int PelvisBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the ordered spine bone indices from lower spine to chest.</summary>
    public int[] SpineBoneIndices { get; init; } = [];

    /// <summary>Gets or sets the head bone index.</summary>
    public int HeadBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the left upper-arm bone index.</summary>
    public int LeftUpperArmBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the left lower-arm (forearm) bone index.</summary>
    public int LeftLowerArmBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the left hand bone index.</summary>
    public int LeftHandBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets optional left forearm twist bone indices.</summary>
    public int[] LeftForearmTwistBoneIndices { get; init; } = [];

    /// <summary>Gets or sets the right upper-arm bone index.</summary>
    public int RightUpperArmBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the right lower-arm (forearm) bone index.</summary>
    public int RightLowerArmBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the right hand bone index.</summary>
    public int RightHandBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets optional right forearm twist bone indices.</summary>
    public int[] RightForearmTwistBoneIndices { get; init; } = [];

    /// <summary>Gets or sets the left upper-leg (thigh) bone index.</summary>
    public int LeftUpperLegBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the left lower-leg (shin) bone index.</summary>
    public int LeftLowerLegBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the left foot bone index.</summary>
    public int LeftFootBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the right upper-leg (thigh) bone index.</summary>
    public int RightUpperLegBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the right lower-leg (shin) bone index.</summary>
    public int RightLowerLegBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the right foot bone index.</summary>
    public int RightFootBoneIndex { get; init; } = -1;

    /// <inheritdoc />
    public void Build(ControlRig rig)
    {
        ArgumentNullException.ThrowIfNull(rig);
        RigHierarchy hierarchy = rig.Hierarchy;

        // 1. Pelvis / COG control.
        if (IsValidBone(hierarchy, PelvisBoneIndex))
        {
            Transform pelvisGlobal = hierarchy.GetBoneGlobalTransform(PelvisBoneIndex);
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = PelvisControlName,
                ControlType = RigControlType.Transform,
                InitialTransform = pelvisGlobal,
                GizmoShape = RigGizmoShape.Circle,
                GizmoColor = new Vector4(1f, 0.85f, 0.1f, 1f),
                GizmoScale = 0.25f,
            });

            string pelvisBoneName = hierarchy.GetBoneName(PelvisBoneIndex);
            rig.AddNode(new ParentConstraintNode(
                "Pelvis_Constraint",
                RigElementKey.Bone(pelvisBoneName),
                [new ParentConstraintSource(RigElementKey.Control(PelvisControlName), 1f)]));
            rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(PelvisControlName), PelvisBoneIndex));
        }

        // 2. Spline Spine.
        if (SpineBoneIndices.Length >= 2 && AllValidBones(hierarchy, SpineBoneIndices))
        {
            Transform startG = hierarchy.GetBoneGlobalTransform(SpineBoneIndices[0]);
            Transform midG = hierarchy.GetBoneGlobalTransform(SpineBoneIndices[SpineBoneIndices.Length / 2]);
            Transform endG = hierarchy.GetBoneGlobalTransform(SpineBoneIndices[^1]);

            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = SpineStartControlName,
                InitialTransform = startG,
                GizmoShape = RigGizmoShape.Box,
                GizmoColor = new Vector4(0.9f, 0.6f, 0.1f, 1f),
            });
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = SpineMidControlName,
                InitialTransform = midG,
                GizmoShape = RigGizmoShape.Box,
                GizmoColor = new Vector4(0.9f, 0.7f, 0.2f, 1f),
            });
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = ChestControlName,
                InitialTransform = endG,
                GizmoShape = RigGizmoShape.Box,
                GizmoColor = new Vector4(1f, 0.8f, 0.2f, 1f),
                GizmoScale = 0.2f,
            });

            rig.AddNode(new SplineIKNode(
                "Spine_SplineIK",
                SpineBoneIndices,
                [
                    RigElementKey.Control(SpineStartControlName),
                    RigElementKey.Control(SpineMidControlName),
                    RigElementKey.Control(ChestControlName),
                ])
            {
                CurveKind = SplineIKCurveKind.CatmullRom,
                AllowStretch = false,
            });

            rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(SpineStartControlName), SpineBoneIndices[0]));
            rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(SpineMidControlName), SpineBoneIndices[SpineBoneIndices.Length / 2]));
            rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(ChestControlName), SpineBoneIndices[^1]));
        }

        // 3. Arms & Legs (Two-Bone FK/IK + Pole + Backward bindings).
        AddLimbIK(
            rig,
            "LeftArm",
            LeftUpperArmBoneIndex,
            LeftLowerArmBoneIndex,
            LeftHandBoneIndex,
            LeftHandControlName,
            LeftArmPoleControlName,
            LeftArmIKBlendControlName,
            new Vector3(0f, 0f, 0.4f),
            new Vector4(0.2f, 0.6f, 1f, 1f));

        AddLimbIK(
            rig,
            "RightArm",
            RightUpperArmBoneIndex,
            RightLowerArmBoneIndex,
            RightHandBoneIndex,
            RightHandControlName,
            RightArmPoleControlName,
            RightArmIKBlendControlName,
            new Vector3(0f, 0f, 0.4f),
            new Vector4(1f, 0.3f, 0.3f, 1f));

        AddLimbIK(
            rig,
            "LeftLeg",
            LeftUpperLegBoneIndex,
            LeftLowerLegBoneIndex,
            LeftFootBoneIndex,
            LeftFootControlName,
            LeftLegPoleControlName,
            LeftLegIKBlendControlName,
            new Vector3(0f, 0f, -0.5f),
            new Vector4(0.2f, 0.8f, 1f, 1f));

        AddLimbIK(
            rig,
            "RightLeg",
            RightUpperLegBoneIndex,
            RightLowerLegBoneIndex,
            RightFootBoneIndex,
            RightFootControlName,
            RightLegPoleControlName,
            RightLegIKBlendControlName,
            new Vector3(0f, 0f, -0.5f),
            new Vector4(1f, 0.4f, 0.4f, 1f));

        // 4. Forearm twist distribution.
        if (IsValidBone(hierarchy, LeftHandBoneIndex) &&
            LeftForearmTwistBoneIndices.Length > 0 &&
            AllValidBones(hierarchy, LeftForearmTwistBoneIndices))
        {
            rig.AddNode(new TwistDistributionNode(
                "LeftForearm_Twist",
                LeftHandBoneIndex,
                LeftForearmTwistBoneIndices)
            {
                TwistAxis = Vector3.UnitX,
            });
        }

        if (IsValidBone(hierarchy, RightHandBoneIndex) &&
            RightForearmTwistBoneIndices.Length > 0 &&
            AllValidBones(hierarchy, RightForearmTwistBoneIndices))
        {
            rig.AddNode(new TwistDistributionNode(
                "RightForearm_Twist",
                RightHandBoneIndex,
                RightForearmTwistBoneIndices)
            {
                TwistAxis = Vector3.UnitX,
            });
        }

        // 5. Head Aim control.
        if (IsValidBone(hierarchy, HeadBoneIndex))
        {
            Transform headG = hierarchy.GetBoneGlobalTransform(HeadBoneIndex);
            Transform aimInit = new(headG.Position + new Vector3(0f, 0f, -1f), Quaternion.Identity, Vector3.One);
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = HeadAimControlName,
                ControlType = RigControlType.Position,
                InitialTransform = aimInit,
                GizmoShape = RigGizmoShape.Pyramid,
                GizmoColor = new Vector4(0.4f, 1f, 0.4f, 1f),
            });

            rig.AddNode(new AimConstraintNode(
                "Head_Aim",
                RigElementKey.Bone(hierarchy.GetBoneName(HeadBoneIndex)),
                RigElementKey.Control(HeadAimControlName))
            {
                MaxYawRadians = MathF.PI * 0.45f,
                MaxPitchRadians = MathF.PI * 0.35f,
            });
        }
    }

    internal static void AddLimbIK(
        ControlRig rig,
        string limbName,
        int rootBone,
        int midBone,
        int tipBone,
        string effectorCtrlName,
        string poleCtrlName,
        string blendCtrlName,
        Vector3 poleOffset,
        Vector4 color)
    {
        RigHierarchy hierarchy = rig.Hierarchy;
        if (!IsValidBone(hierarchy, rootBone) || !IsValidBone(hierarchy, midBone) || !IsValidBone(hierarchy, tipBone))
        {
            return;
        }

        Transform midGlobal = hierarchy.GetBoneGlobalTransform(midBone);
        Transform tipGlobal = hierarchy.GetBoneGlobalTransform(tipBone);

        hierarchy.AddControl(new RigControlDescriptor
        {
            Name = effectorCtrlName,
            ControlType = RigControlType.Transform,
            InitialTransform = tipGlobal,
            GizmoShape = RigGizmoShape.Box,
            GizmoColor = color,
            GizmoScale = 0.12f,
        });

        hierarchy.AddControl(new RigControlDescriptor
        {
            Name = poleCtrlName,
            ControlType = RigControlType.Position,
            InitialTransform = new Transform(midGlobal.Position + poleOffset, Quaternion.Identity, Vector3.One),
            GizmoShape = RigGizmoShape.Sphere,
            GizmoColor = color,
            GizmoScale = 0.08f,
        });

        hierarchy.AddControl(new RigControlDescriptor
        {
            Name = blendCtrlName,
            ControlType = RigControlType.Float,
            InitialFloatValue = 1f,
            MinFloat = 0f,
            MaxFloat = 1f,
        });

        rig.AddNode(new TwoBoneIKNode(
            $"{limbName}_TwoBoneIK",
            rootBone,
            midBone,
            tipBone,
            RigElementKey.Control(effectorCtrlName),
            RigElementKey.Control(poleCtrlName))
        {
            BlendCurveName = blendCtrlName,
        });

        rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(effectorCtrlName), tipBone));
    }

    private static bool IsValidBone(RigHierarchy hierarchy, int index) =>
        (uint)index < (uint)hierarchy.BoneCount;

    private static bool AllValidBones(RigHierarchy hierarchy, int[] indices)
    {
        for (int i = 0; i < indices.Length; i++)
        {
            if (!IsValidBone(hierarchy, indices[i]))
            {
                return false;
            }
        }

        return true;
    }
}
