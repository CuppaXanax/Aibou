using System.Numerics;
using Aibou.Animation.Humanoid;
using Aibou.Animation.Rigging.Modules;
using Aibou.Animation.Rigging.Nodes;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging;

/// <summary>Builds editable control rigs from resolved role bindings without renaming skeleton joints.</summary>
public static class ProfileRig
{
    /// <summary>
    /// Generates the available biped or quadruped controls, omitting incomplete IK chains.
    /// Custom roles generate local Role_CTRL controls. A common prefix plus Upper, Lower
    /// and Tip also generates Prefix_IK_CTRL, Prefix_Pole_CTRL and Prefix_IKBlend.
    /// Model forward defaults to −Z and up to +Y; joint axes are derived from the bind pose.
    /// </summary>
    public static ControlRig Create(SkeletonRoleProfile profile, Vector3 modelForward = default, Vector3 modelUp = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Vector3 forward = modelForward.NormalizeSafe(-Vector3.UnitZ);
        Vector3 up = modelUp.NormalizeSafe(Vector3.UnitY).ProjectOnPlane(forward);
        if (!up.TryNormalize(out up))
        {
            GeometryMath.BuildOrthonormalBasis(forward, out _, out up);
        }

        var rig = new ControlRig(profile.Skeleton);
        RigHierarchy hierarchy = rig.Hierarchy;
        IReadOnlyDictionary<string, int> roles = profile.Roles;
        int Bone(string role) => roles.GetValueOrDefault(role, -1);
        int head = Bone("Head");
        switch (profile.Kind)
        {
            case SkeletonProfileKind.Custom:
                BuildCustom(rig, roles);
                break;
            case SkeletonProfileKind.Quadruped:
                rig.AddModule(new QuadrupedRigModule
                {
                    RootBoneIndex = roles.GetValueOrDefault("Root", Bone("Hips")),
                    HeadBoneIndex = head,
                    SpineBoneIndices = Chain(hierarchy, [Bone("Spine"), Bone("SpineMid"), Bone("SpineUpper"), Bone("Chest")]),
                    TailBoneIndices = Chain(hierarchy, roles.Where(pair =>
                        pair.Key.StartsWith("Tail", StringComparison.OrdinalIgnoreCase) && int.TryParse(pair.Key.AsSpan(4), out _))
                        .OrderBy(pair => int.Parse(pair.Key.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture))
                        .Select(pair => pair.Value)),
                    FrontLeftPawBoneIndex = Bone("FrontLeftPaw"),
                    FrontRightPawBoneIndex = Bone("FrontRightPaw"),
                    BackLeftPawBoneIndex = Bone("BackLeftPaw"),
                    BackRightPawBoneIndex = Bone("BackRightPaw"),
                });
                break;
            default:
                rig.AddModule(new BipedRigModule
                {
                    PelvisBoneIndex = Bone("Hips"),
                    HeadBoneIndex = head,
                    SpineBoneIndices = Chain(hierarchy, [Bone("Spine"), Bone("SpineLower"), Bone("Chest"), Bone("SpineUpper"), Bone("UpperChest")]),
                    LeftUpperArmBoneIndex = Bone("LeftUpperArm"),
                    LeftLowerArmBoneIndex = Bone("LeftLowerArm"),
                    LeftHandBoneIndex = Tip("LeftUpperArm", "LeftLowerArm", "LeftHand"),
                    RightUpperArmBoneIndex = Bone("RightUpperArm"),
                    RightLowerArmBoneIndex = Bone("RightLowerArm"),
                    RightHandBoneIndex = Tip("RightUpperArm", "RightLowerArm", "RightHand"),
                    LeftUpperLegBoneIndex = Bone("LeftUpperLeg"),
                    LeftLowerLegBoneIndex = Bone("LeftLowerLeg"),
                    LeftFootBoneIndex = Tip("LeftUpperLeg", "LeftLowerLeg", "LeftFoot"),
                    RightUpperLegBoneIndex = Bone("RightUpperLeg"),
                    RightLowerLegBoneIndex = Bone("RightLowerLeg"),
                    RightFootBoneIndex = Tip("RightUpperLeg", "RightLowerLeg", "RightFoot"),
                });
                break;
        }

        foreach (IRigNode node in rig.Nodes)
        {
            switch (node)
            {
                case AimConstraintNode aim:
                    Transform bind = hierarchy.GetBoneGlobalTransform(head);
                    Quaternion inverse = Quaternion.Conjugate(bind.Rotation);
                    aim.LocalForwardAxis = Vector3.Transform(forward, inverse);
                    aim.LocalUpAxis = Vector3.Transform(up, inverse);
                    aim.WorldUpAxis = up;
                    Transform look = new(bind.Position + forward, Quaternion.Identity, Vector3.One);
                    hierarchy.SetGlobalTransform(aim.AimTargetControl, look);
                    rig.AddBackwardBinding(new RigBackwardBinding(aim.AimTargetControl, head, RigTransformMath.InverseCompose(bind, look)));
                    break;
                case TwoBoneIKNode ik:
                    FitPole(hierarchy, ik, ik.Name.Contains("Arm", StringComparison.Ordinal) ? -forward : forward);
                    break;
                case SplineIKNode spline:
                    spline.CaptureBindFrames(hierarchy);
                    break;
            }
        }

        return rig;

        int Tip(string upper, string lower, string tip) =>
            IsLimb(hierarchy, Bone(upper), Bone(lower), Bone(tip)) ? Bone(tip) : -1;
    }

    private static void BuildCustom(ControlRig rig, IReadOnlyDictionary<string, int> roles)
    {
        RigHierarchy hierarchy = rig.Hierarchy;
        foreach ((string role, int index) in roles)
        {
            string control = role + "_CTRL";
            int parent = hierarchy.GetBoneParentIndex(index);
            hierarchy.AddControl(new RigControlDescriptor
            {
                Name = control,
                ParentKey = parent < 0 ? default : RigElementKey.Bone(hierarchy.GetBoneName(parent)),
                InitialTransform = hierarchy.GetBoneInitialLocalTransform(index),
            });
            rig.AddNode(new LocalControlNode(control, index));
            rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(control), index));
        }

        foreach ((string role, int tip) in roles)
        {
            if (!role.EndsWith("Tip", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string prefix = role[..^3];
            if (roles.TryGetValue(prefix + "Upper", out int upper) &&
                roles.TryGetValue(prefix + "Lower", out int lower) && IsLimb(hierarchy, upper, lower, tip))
            {
                BipedRigModule.AddLimbIK(rig, prefix, upper, lower, tip, prefix + "_IK_CTRL",
                    prefix + "_Pole_CTRL", prefix + "_IKBlend", Vector3.Zero, Vector4.One);
                rig.SetControlFloat(prefix + "_IKBlend", 0f);
            }
        }
    }

    private static void FitPole(RigHierarchy hierarchy, TwoBoneIKNode ik, Vector3 fallback)
    {
        Vector3 root = hierarchy.GetBoneGlobalTransform(ik.RootBoneIndex).Position;
        Vector3 mid = hierarchy.GetBoneGlobalTransform(ik.MidBoneIndex).Position;
        Vector3 tip = hierarchy.GetBoneGlobalTransform(ik.TipBoneIndex).Position;
        Vector3 axis = (tip - root).NormalizeSafe((mid - root).NormalizeSafe(Vector3.UnitX));
        if (!(mid - root).ProjectOnPlane(axis).TryNormalize(out Vector3 bend) &&
            !fallback.ProjectOnPlane(axis).TryNormalize(out bend))
        {
            GeometryMath.BuildOrthonormalBasis(axis, out bend, out _);
        }

        float distance = (Vector3.Distance(root, mid) + Vector3.Distance(mid, tip)) * 0.5f;
        hierarchy.SetGlobalTransform(ik.PoleControl, new Transform(mid + bend * distance, Quaternion.Identity, Vector3.One));
    }

    private static bool IsLimb(RigHierarchy hierarchy, int upper, int lower, int tip) =>
        upper >= 0 && lower >= 0 && tip >= 0 && IsAncestor(hierarchy, upper, lower) && IsAncestor(hierarchy, lower, tip);

    private static int[] Chain(RigHierarchy hierarchy, IEnumerable<int> indices)
    {
        int[] chain = indices.Where(index => index >= 0).ToArray();
        for (int i = 1; i < chain.Length; i++)
        {
            if (!IsAncestor(hierarchy, chain[i - 1], chain[i]))
            {
                return [];
            }
        }

        return chain;
    }

    private static bool IsAncestor(RigHierarchy hierarchy, int ancestor, int child)
    {
        for (int i = hierarchy.GetBoneParentIndex(child); i >= 0; i = hierarchy.GetBoneParentIndex(i))
        {
            if (i == ancestor)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class LocalControlNode(string control, int index) : IRigNode
    {
        private readonly RigElementKey _control = RigElementKey.Control(control);

        public string Name { get; } = control + "_FK";
        public bool Enabled { get; set; } = true;

        public void Evaluate(RigEvaluationContext context) =>
            context.Hierarchy.SetBoneLocalTransform(index, context.Hierarchy.GetLocalTransform(_control));
    }
}
