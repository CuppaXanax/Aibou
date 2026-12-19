using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.Humanoid;
using Aibou.Animation.Rigging;
using Aibou.Animation.Rigging.Modules;
using Aibou.Animation.Rigging.Nodes;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Xunit;

namespace Aibou.UnitTests;

public sealed class SkeletonRoleProfileTests
{
    [Theory]
    [InlineData(SkeletonProfileKind.UnrealMannequin)]
    [InlineData(SkeletonProfileKind.MetaHuman)]
    public void ExtendedSpineAndFingersMapWithoutClaimingCorrectiveBones(SkeletonProfileKind kind)
    {
        AibouSkeleton body = new()
        {
            Joints =
            [
                Joint("rig:pelvis"), Joint("rig:spine_01", 0), Joint("spine_02", 1),
                Joint("spine_03", 2), Joint("spine_04", 3), Joint("spine_05", 4),
                Joint("neck_01", 5), Joint("neck_02", 6), Joint("head", 7),
                Joint("lowerarm_twist_01_l", 5), Joint("index_01_l", 5), Joint("ball_r", 0),
            ],
        };
        SkeletonRoleProfile profile = SkeletonRoleProfile.Build(body, kind);
        Assert.Equal(3, profile.HumanoidMap.GetJointIndex(HumanoidBone.Chest));
        Assert.Equal(5, profile.Roles["upperChest"]);
        Assert.Equal(10, profile.Roles["LeftIndexProximal"]);
        Assert.Equal(11, profile.Roles["RightToes"]);
        Assert.DoesNotContain(9, profile.Roles.Values);
        Assert.DoesNotContain(profile.Diagnostics, message => message.Contains("Shoulder", StringComparison.Ordinal));
    }

    [Fact]
    public void MetadataAndOverridesWinAndThumbConventionsShareRoles()
    {
        AibouSkeleton vrm = new()
        {
            Joints =
            [
                Joint("Head"), Joint("BoneA", metadata: "head"), Joint("BoneB", metadata: "rightEye"),
                Joint("BoneC", metadata: "leftThumbMetacarpal"), Joint("BoneD", metadata: "leftThumbProximal"),
            ],
        };
        SkeletonRoleProfile profile = SkeletonRoleProfile.Build(vrm);
        Assert.Equal(1, profile.Roles["Head"]);
        Assert.Equal(2, profile.Roles["RightEye"]);
        SkeletonRoleProfile overridden = SkeletonRoleProfile.Build(vrm,
            overrides: new Dictionary<string, int> { ["head"] = 0, ["RightEye"] = -1, ["Hips"] = 99 });
        Assert.Equal(0, overridden.Roles["Head"]);
        Assert.False(overridden.Roles.ContainsKey("RightEye"));
        Assert.Contains(overridden.Diagnostics, message => message.Contains("99", StringComparison.Ordinal));

        AibouSkeleton unity = new() { Joints = [Joint("Left Thumb Proximal"), Joint("LeftThumbIntermediate", 0)] };
        var pose = new SkeletonPose(unity);
        pose.LocalRotations[1] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.6f);
        var output = new SkeletonPose(vrm);
        new VrmaRetargeter(SkeletonRoleProfile.Build(unity), profile).Retarget(pose, output);
        SameRotation(Quaternion.Identity, output.LocalRotations[3]);
        SameRotation(pose.LocalRotations[1], output.LocalRotations[4]);
    }

    [Fact]
    public void TransferFoldsAnimatedHelpersAndConvertsTranslationAcrossDifferentParentAxes()
    {
        Quaternion quarterTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        Quaternion otherAxis = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        AibouSkeleton source = new()
        {
            Joints =
            [
                Joint("Scene", rotation: quarterTurn), Joint("pelvis", 0, Vector3.UnitX),
                Joint("neck_01", 1), Joint("neck_02", 2), Joint("head", 3),
            ],
        };
        AibouSkeleton target = new()
        {
            Joints =
            [
                Joint("Head", 2, rotation: quarterTurn), Joint("Parent", rotation: otherAxis),
                Joint("Hips", 1, 2 * Vector3.UnitY), Joint("untouched", 0),
            ],
        };
        var input = new SkeletonPose(source);
        var output = new SkeletonPose(target);
        var transfer = new VrmaRetargeter(SkeletonRoleProfile.Build(source, SkeletonProfileKind.MetaHuman),
            SkeletonRoleProfile.Build(target));
        output.LocalRotations[3] = otherAxis;
        transfer.Retarget(input, output);
        SameRotation(quarterTurn, output.LocalRotations[0]);
        input.LocalPositions[1] += Vector3.UnitY * 0.5f;
        input.LocalRotations[3] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.45f);
        transfer.Retarget(input, output);
        Quaternion modelDelta = quarterTurn * input.LocalRotations[3] * Quaternion.Conjugate(quarterTurn);
        SameRotation(modelDelta * otherAxis * quarterTurn, otherAxis * output.LocalRotations[2] * output.LocalRotations[0]);
        SameRotation(otherAxis, output.LocalRotations[3]);
        Vector3 displacement = Vector3.Transform(output.LocalPositions[2] - 2 * Vector3.UnitY, otherAxis);
        Assert.InRange(Vector3.Distance(displacement, -Vector3.UnitX), 0f, 1e-5f);
    }

    [Fact]
    public void PartialArmBuildsOnlyConnectedIkAndUsesBindBendPlane()
    {
        AibouSkeleton skeleton = new()
        {
            Joints =
            [
                Joint("upperarm_l", rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2)),
                Joint("lowerarm_l", 0, new Vector3(1, 0.25f, 0)), Joint("hand_l", 1, new Vector3(1, -0.25f, 0)),
                Joint("upperarm_r"), Joint("lowerarm_r", 3), Joint("hand_r", 0),
            ],
        };
        SkeletonRoleProfile profile = SkeletonRoleProfile.Build(skeleton);
        Assert.Contains(profile.Diagnostics, message => message.Contains("Disconnected", StringComparison.Ordinal));
        ControlRig rig = ProfileRig.Create(profile);
        TwoBoneIKNode arm = Assert.Single(rig.Nodes.OfType<TwoBoneIKNode>());
        Assert.True(rig.Hierarchy.GetGlobalTransform(arm.PoleControl).Position.X < -0.25f);
        Vector3 target = new(-0.4f, 1.3f, 0.3f);
        rig.SetControlGlobalTransform(BipedRigModule.LeftHandControlName, new Transform(target, Quaternion.Identity, Vector3.One));
        rig.Evaluate(1f / 60f);
        Assert.InRange(Vector3.Distance(target, rig.Hierarchy.GetBoneGlobalTransform(2).Position), 0f, 0.001f);
    }

    [Fact]
    public void StraightArmKeepsBindPoseUntilTargetMoves()
    {
        Quaternion roll = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.65f);
        AibouSkeleton skeleton = new()
        {
            Joints = [Joint("LeftUpperArm", rotation: roll), Joint("LeftLowerArm", 0, Vector3.UnitX), Joint("LeftHand", 1, Vector3.UnitX)],
        };
        ControlRig rig = ProfileRig.Create(SkeletonRoleProfile.Build(skeleton));
        rig.Evaluate(0f);
        SameRotation(roll, rig.Hierarchy.GetBoneLocalTransform(0).Rotation);
        SameRotation(Quaternion.Identity, rig.Hierarchy.GetBoneLocalTransform(1).Rotation);
        Assert.Equal(2 * Vector3.UnitX, rig.Hierarchy.GetBoneGlobalTransform(2).Position);
    }

    [Fact]
    public void QuadrupedBuildsOnlyAvailablePawEffectorsAndKeepsHeadRollAtRest()
    {
        Quaternion roll = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.7f);
        AibouSkeleton skeleton = new()
        {
            Joints =
            [
                Joint("Root"), Joint("FL_Upper", 0, Vector3.UnitX), Joint("FL_Lower", 1, -Vector3.UnitY),
                Joint("FL_Paw", 2, -Vector3.UnitY), Joint("Head", 0, Vector3.UnitY, roll),
                Joint("Tail_01", 0, Vector3.UnitZ), Joint("Tail_02", 5, Vector3.UnitZ),
            ],
        };
        SkeletonRoleProfile profile = SkeletonRoleProfile.Build(skeleton);
        Assert.Equal(SkeletonProfileKind.Quadruped, profile.Kind);
        ControlRig rig = ProfileRig.Create(profile);
        Assert.Equal(2, Assert.Single(rig.Nodes.OfType<FullBodyIKNode>()).Effectors.Length);
        Assert.Single(rig.Nodes.OfType<SplineIKNode>());
        rig.Evaluate(1f / 60f);
        SameRotation(roll, rig.Hierarchy.GetBoneGlobalTransform(4).Rotation);
    }

    [Fact]
    public void CustomRolesTransferPrismaticMotionAndGenerateFkAndSwitchableIk()
    {
        AibouSkeleton source = new() { Joints = [Joint("servo")] };
        AibouSkeleton target = new()
        {
            Joints = [Joint("A"), Joint("B", 0, Vector3.UnitX), Joint("C", 1, Vector3.UnitX)],
        };
        SkeletonRoleProfile from = SkeletonRoleProfile.Build(source, SkeletonProfileKind.Custom,
            new Dictionary<string, int> { ["CraneLower"] = 0 });
        SkeletonRoleProfile to = SkeletonRoleProfile.Build(target, SkeletonProfileKind.Custom,
            new Dictionary<string, int> { ["CraneUpper"] = 0, ["CraneLower"] = 1, ["CraneTip"] = 2 });
        var input = new SkeletonPose(source);
        var output = new SkeletonPose(target);
        input.LocalPositions[0] = Vector3.UnitY;
        new VrmaRetargeter(from, to).Retarget(input, output);
        Assert.Equal(Vector3.UnitX + Vector3.UnitY, output.LocalPositions[1]);
        ControlRig rig = ProfileRig.Create(to);
        rig.Hierarchy.ImportFromPose(output);
        rig.EvaluateBackwards();
        rig.Evaluate(0f);
        Assert.Equal(output.LocalPositions[1], rig.Hierarchy.GetBoneLocalTransform(1).Position);
        rig.SetControlFloat("Crane_IKBlend", 1f);
        rig.SetControlGlobalTransform("Crane_IK_CTRL", new Transform(Vector3.UnitY, Quaternion.Identity, Vector3.One));
        rig.Evaluate(0f);
        Assert.InRange(Vector3.Distance(Vector3.UnitY, rig.Hierarchy.GetBoneGlobalTransform(2).Position), 0f, 0.001f);
    }

    private static SkeletonJoint Joint(string name, int parent = -1, Vector3 position = default,
        Quaternion? rotation = null, string? metadata = null) => new()
        {
            Name = name,
            ParentIndex = parent,
            RestLocalTransform = new Transform(position, rotation ?? Quaternion.Identity, Vector3.One),
            HumanoidBoneName = metadata,
        };

    private static void SameRotation(Quaternion expected, Quaternion actual) =>
        Assert.InRange(MathF.Abs(Quaternion.Dot(expected, actual)), 0.99999f, 1.00001f);
}
