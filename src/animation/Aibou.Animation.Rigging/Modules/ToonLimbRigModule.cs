using System.Numerics;
using Aibou.Animation.Rigging.Nodes;

namespace Aibou.Animation.Rigging.Modules;

/// <summary>
/// Composable rig module that builds a rubber-hose squash-and-stretch toon limb combining
/// <see cref="SplineIKNode"/>, volume-preserving <see cref="SquashStretchNode"/>, and a bouncy <see cref="SpringControlNode"/>.
/// </summary>
public sealed class ToonLimbRigModule : IRigModule
{
    /// <inheritdoc />
    public string Name => $"{LimbName}_ToonLimbRig";

    /// <summary>Gets or sets the prefix used to name this limb's controls, curves, and nodes.</summary>
    public string LimbName { get; init; } = "ToonLimb";

    /// <summary>Gets or sets the ordered bone indices forming the rubber-hose limb chain (at least 2 bones).</summary>
    public int[] BoneIndices { get; init; } = [];

    /// <summary>Gets or sets the local bone axis along which squash-and-stretch is applied (default <c>+Y</c>).</summary>
    public Vector3 StretchAxis { get; init; } = Vector3.UnitY;

    /// <summary>Gets or sets the spring angular frequency in radians per second.</summary>
    public float SpringFrequency { get; init; } = 20f;

    /// <summary>Gets or sets the spring damping ratio (<c>&lt; 1</c> produces lively toon overshoot/bounce).</summary>
    public float SpringDamping { get; init; } = 0.3f;

    /// <summary>Gets the control name for the start of the rubber-hose limb.</summary>
    public string StartControlName => $"{LimbName}_Start_CTRL";

    /// <summary>Gets the control name for the mid bend of the rubber-hose limb.</summary>
    public string MidControlName => $"{LimbName}_Mid_CTRL";

    /// <summary>Gets the control name for the end effector of the rubber-hose limb.</summary>
    public string EndControlName => $"{LimbName}_End_CTRL";

    /// <summary>Gets the curve name carrying the limb stretch ratio for volume-preserving squash-and-stretch.</summary>
    public string StretchCurveName => $"{LimbName}_SquashStretch";

    /// <inheritdoc />
    public void Build(ControlRig rig)
    {
        ArgumentNullException.ThrowIfNull(rig);
        if (BoneIndices.Length < 2)
        {
            throw new InvalidOperationException("ToonLimbRigModule requires at least two bone indices.");
        }

        RigHierarchy hierarchy = rig.Hierarchy;
        int startBone = BoneIndices[0];
        int midBone = BoneIndices[BoneIndices.Length / 2];
        int endBone = BoneIndices[^1];

        hierarchy.AddControl(new RigControlDescriptor
        {
            Name = StartControlName,
            InitialTransform = hierarchy.GetBoneGlobalTransform(startBone),
            GizmoShape = RigGizmoShape.Sphere,
            GizmoColor = new Vector4(1f, 0.7f, 0.2f, 1f),
        });
        hierarchy.AddControl(new RigControlDescriptor
        {
            Name = MidControlName,
            InitialTransform = hierarchy.GetBoneGlobalTransform(midBone),
            GizmoShape = RigGizmoShape.Sphere,
            GizmoColor = new Vector4(0.3f, 1f, 0.6f, 1f),
        });
        hierarchy.AddControl(new RigControlDescriptor
        {
            Name = EndControlName,
            InitialTransform = hierarchy.GetBoneGlobalTransform(endBone),
            GizmoShape = RigGizmoShape.Arrow,
            GizmoColor = new Vector4(1f, 0.3f, 0.7f, 1f),
        });

        hierarchy.AddCurve(StretchCurveName, 1f);

        // 1. Rubber-hose Spline IK with stretch enabled.
        rig.AddNode(new SplineIKNode(
            $"{LimbName}_SplineIK",
            BoneIndices,
            [
                RigElementKey.Control(StartControlName),
                RigElementKey.Control(MidControlName),
                RigElementKey.Control(EndControlName),
            ])
        {
            CurveKind = SplineIKCurveKind.CubicBezier,
            AllowStretch = true,
            BoneForwardAxis = StretchAxis,
            StretchRatioOutputCurveName = StretchCurveName,
        });

        // 2. Volume-preserving squash & stretch driven by the spline stretch ratio.
        rig.AddNode(new SquashStretchNode($"{LimbName}_SquashStretch", BoneIndices)
        {
            StretchAxis = StretchAxis,
            DriverCurveName = StretchCurveName,
            VolumePreservation = 1f,
        });

        // 3. Bouncy secondary spring motion on the tip bone.
        rig.AddNode(new SpringControlNode(
            $"{LimbName}_TipSpring",
            RigElementKey.Bone(hierarchy.GetBoneName(endBone)))
        {
            AngularFrequency = SpringFrequency,
            DampingRatio = SpringDamping,
            ApplyToPosition = true,
        });

        rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(StartControlName), startBone));
        rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(MidControlName), midBone));
        rig.AddBackwardBinding(new RigBackwardBinding(RigElementKey.Control(EndControlName), endBone));
    }
}
