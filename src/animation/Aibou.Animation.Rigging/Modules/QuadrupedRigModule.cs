using System.Numerics;
using Aibou.Animation.Rigging.Nodes;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Modules;

/// <summary>
/// Composable rig module that builds a 4-legged creature control rig with root/COG control,
/// 4-leg <see cref="FullBodyIKNode"/> with paw controls, spline spine and tail, and head aim control.
/// </summary>
public sealed class QuadrupedRigModule : IRigModule
{
    /// <summary>Control name for the root / center-of-gravity transform.</summary>
    public const string RootControlName = "Root_CTRL";

    /// <summary>Control name for the front-left paw effector.</summary>
    public const string FrontLeftPawControlName = "FrontLeftPaw_CTRL";

    /// <summary>Control name for the front-right paw effector.</summary>
    public const string FrontRightPawControlName = "FrontRightPaw_CTRL";

    /// <summary>Control name for the back-left paw effector.</summary>
    public const string BackLeftPawControlName = "BackLeftPaw_CTRL";

    /// <summary>Control name for the back-right paw effector.</summary>
    public const string BackRightPawControlName = "BackRightPaw_CTRL";

    /// <summary>Control name for the spine mid control.</summary>
    public const string SpineMidControlName = "SpineMid_CTRL";

    /// <summary>Control name for the chest control.</summary>
    public const string ChestControlName = "Chest_CTRL";

    /// <summary>Control name for the tail mid control.</summary>
    public const string TailMidControlName = "TailMid_CTRL";

    /// <summary>Control name for the tail tip control.</summary>
    public const string TailTipControlName = "TailTip_CTRL";

    /// <summary>Control name for the head aim target.</summary>
    public const string HeadAimControlName = "HeadAim_CTRL";

    /// <inheritdoc />
    public string Name { get; init; } = "QuadrupedRig";

    /// <summary>Gets or sets the root / pelvis bone index.</summary>
    public int RootBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the front-left paw (tip) bone index.</summary>
    public int FrontLeftPawBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the front-right paw (tip) bone index.</summary>
    public int FrontRightPawBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the back-left paw (tip) bone index.</summary>
    public int BackLeftPawBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the back-right paw (tip) bone index.</summary>
    public int BackRightPawBoneIndex { get; init; } = -1;

    /// <summary>Gets or sets the ordered spine bone indices.</summary>
    public int[] SpineBoneIndices { get; init; } = [];

    /// <summary>Gets or sets the ordered tail bone indices.</summary>
    public int[] TailBoneIndices { get; init; } = [];

    /// <summary>Gets or sets the head bone index.</summary>
    public int HeadBoneIndex { get; init; } = -1;

    /// <inheritdoc />
    public void Build(ControlRig rig)
    {
        ArgumentNullException.ThrowIfNull(rig);
        RigHierarchy hierarchy = rig.Hierarchy;

        var effectors = new List<FullBodyIKEffector>(5);

        if (IsValidBone(hierarchy, RootBoneIndex))
        {
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = RootControlName,
                InitialTransform = hierarchy.GetBoneGlobalTransform(RootBoneIndex),
                GizmoShape = RigGizmoShape.Circle,
                GizmoColor = new Vector4(1f, 0.85f, 0.1f, 1f),
                GizmoScale = 0.3f,
            });
            effectors.Add(new FullBodyIKEffector(RootBoneIndex, RigElementKey.Control(RootControlName), 0.75f, 0f));
            rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(RootControlName), RootBoneIndex));
        }

        AddPawEffector(rig, effectors, FrontLeftPawBoneIndex, FrontLeftPawControlName, new Vector4(0.2f, 0.7f, 1f, 1f));
        AddPawEffector(rig, effectors, FrontRightPawBoneIndex, FrontRightPawControlName, new Vector4(1f, 0.35f, 0.35f, 1f));
        AddPawEffector(rig, effectors, BackLeftPawBoneIndex, BackLeftPawControlName, new Vector4(0.2f, 0.9f, 0.8f, 1f));
        AddPawEffector(rig, effectors, BackRightPawBoneIndex, BackRightPawControlName, new Vector4(1f, 0.55f, 0.35f, 1f));

        // 1. Spline Spine (if present) runs before FBIK or after — running Spine spline first sets torso shape, then FBIK solves all 4 legs!
        if (SpineBoneIndices.Length >= 2 && AllValidBones(hierarchy, SpineBoneIndices))
        {
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = SpineMidControlName,
                InitialTransform = hierarchy.GetBoneGlobalTransform(SpineBoneIndices[SpineBoneIndices.Length / 2]),
                GizmoShape = RigGizmoShape.Box,
                GizmoColor = new Vector4(0.9f, 0.7f, 0.2f, 1f),
            });
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = ChestControlName,
                InitialTransform = hierarchy.GetBoneGlobalTransform(SpineBoneIndices[^1]),
                GizmoShape = RigGizmoShape.Box,
                GizmoColor = new Vector4(1f, 0.8f, 0.2f, 1f),
            });

            RigElementKey startKey = RigElementKey.Bone(hierarchy.GetBoneName(SpineBoneIndices[0]));

            rig.AddNode(new SplineIKNode(
                "Quadruped_Spine_SplineIK",
                SpineBoneIndices,
                [
                    startKey,
                    RigElementKey.Control(SpineMidControlName),
                    RigElementKey.Control(ChestControlName),
                ])
            {
                CurveKind = SplineIKCurveKind.CatmullRom,
                BoneForwardAxis = -Vector3.UnitZ,
                WorldUpAxis = Vector3.UnitY,
            });
        }

        // 2. 4-leg FullBodyIK solver.
        if (effectors.Count > 0)
        {
            var fbik = new FullBodyIKNode(
                "Quadruped_FullBodyIK",
                effectors.ToArray(),
                hierarchy.BoneCount)
            {
                RootBoneIndex = IsValidBone(hierarchy, RootBoneIndex) ? RootBoneIndex : 0,
                PinRoot = false,
                Iterations = 16,
            };
            rig.AddNode(fbik);
        }

        // 3. Spline Tail.
        if (TailBoneIndices.Length >= 2 && AllValidBones(hierarchy, TailBoneIndices))
        {
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = TailMidControlName,
                InitialTransform = hierarchy.GetBoneGlobalTransform(TailBoneIndices[TailBoneIndices.Length / 2]),
                GizmoShape = RigGizmoShape.Sphere,
                GizmoColor = new Vector4(0.9f, 0.4f, 0.9f, 1f),
            });
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = TailTipControlName,
                InitialTransform = hierarchy.GetBoneGlobalTransform(TailBoneIndices[^1]),
                GizmoShape = RigGizmoShape.Sphere,
                GizmoColor = new Vector4(1f, 0.3f, 0.8f, 1f),
            });

            rig.AddNode(new SplineIKNode(
                "Quadruped_Tail_SplineIK",
                TailBoneIndices,
                [
                    RigElementKey.Bone(hierarchy.GetBoneName(TailBoneIndices[0])),
                    RigElementKey.Control(TailMidControlName),
                    RigElementKey.Control(TailTipControlName),
                ])
            {
                CurveKind = SplineIKCurveKind.CatmullRom,
                BoneForwardAxis = Vector3.UnitZ,
                WorldUpAxis = Vector3.UnitY,
            });
        }

        // 4. Head Aim.
        if (IsValidBone(hierarchy, HeadBoneIndex))
        {
            Transform headG = hierarchy.GetBoneGlobalTransform(HeadBoneIndex);
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = HeadAimControlName,
                ControlType = RigControlType.Position,
                InitialTransform = new Transform(headG.Position + new Vector3(0f, 0f, -1.5f), Quaternion.Identity, Vector3.One),
                GizmoShape = RigGizmoShape.Pyramid,
                GizmoColor = new Vector4(0.4f, 1f, 0.4f, 1f),
            });

            rig.AddNode(new AimConstraintNode(
                "Quadruped_Head_Aim",
                RigElementKey.Bone(hierarchy.GetBoneName(HeadBoneIndex)),
                RigElementKey.Control(HeadAimControlName))
            {
                MaxYawRadians = MathF.PI * 0.45f,
                MaxPitchRadians = MathF.PI * 0.35f,
            });
        }
    }

    private static void AddPawEffector(
        ControlRig rig,
        List<FullBodyIKEffector> effectors,
        int pawBoneIndex,
        string controlName,
        Vector4 color)
    {
        RigHierarchy hierarchy = rig.Hierarchy;
        if (!IsValidBone(hierarchy, pawBoneIndex))
        {
            return;
        }

        hierarchy.AddControl(new RigControlDescriptor
        {
            Name = controlName,
            InitialTransform = hierarchy.GetBoneGlobalTransform(pawBoneIndex),
            GizmoShape = RigGizmoShape.Box,
            GizmoColor = color,
            GizmoScale = 0.12f,
        });

        effectors.Add(new FullBodyIKEffector(pawBoneIndex, RigElementKey.Control(controlName), 1f, 0f));
        rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(controlName), pawBoneIndex));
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
