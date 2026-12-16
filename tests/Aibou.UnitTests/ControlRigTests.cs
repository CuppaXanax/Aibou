using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.Rigging;
using Aibou.Animation.Rigging.Modules;
using Aibou.Animation.Rigging.Nodes;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ControlRigTests
{
    [Fact]
    public void BipedRig_FkIkSwitch_PoleVector_TwistDistribution_SpaceSwitch_AndBackwardBake()
    {
        AibouSkeleton skeleton = CreateBipedSkeleton();
        var rig = new ControlRig(skeleton);

        var biped = new BipedRigModule
        {
            PelvisBoneIndex = 0,
            SpineBoneIndices = [1, 2, 3],
            HeadBoneIndex = 4,
            LeftUpperArmBoneIndex = 5,
            LeftLowerArmBoneIndex = 6,
            LeftHandBoneIndex = 7,
            LeftForearmTwistBoneIndices = [8, 9],
            RightUpperArmBoneIndex = 10,
            RightLowerArmBoneIndex = 11,
            RightHandBoneIndex = 12,
            LeftUpperLegBoneIndex = 13,
            LeftLowerLegBoneIndex = 14,
            LeftFootBoneIndex = 15,
            RightUpperLegBoneIndex = 16,
            RightLowerLegBoneIndex = 17,
            RightFootBoneIndex = 18,
        };
        rig.AddModule(biped);

        // Add a space-switching prop null ("Sword_NULL") that can follow World (0), Pelvis (1), or Chest (2).
        rig.Hierarchy.AddNull("Sword_NULL", Transform.Identity);
        var swordSpaceNode = new ParentConstraintNode(
            "Sword_SpaceSwitch",
            RigElementKey.Null("Sword_NULL"),
            [
                new ParentConstraintSource(default, 0f, new Transform(new Vector3(5f, 0f, 0f), Quaternion.Identity, Vector3.One)),
                new ParentConstraintSource(RigElementKey.Bone("Pelvis"), 1f, new Transform(new Vector3(0.2f, 0f, 0f), Quaternion.Identity, Vector3.One)),
                new ParentConstraintSource(RigElementKey.Bone("Chest"), 0f, new Transform(new Vector3(0f, 0.1f, -0.3f), Quaternion.Identity, Vector3.One)),
            ]);
        rig.AddNode(swordSpaceNode);

        // 1. FK/IK switching on Left Arm.
        Vector3 restHandPos = rig.Hierarchy.GetBoneGlobalTransform(7).Position;
        Vector3 ikTargetPos = new(0.45f, 1.35f, -0.25f);
        Quaternion twistedHandRot = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.5f);

        rig.SetControlGlobalTransform(BipedRigModule.LeftHandControlName, new Transform(ikTargetPos, twistedHandRot, Vector3.One));
        rig.SetControlGlobalTransform(BipedRigModule.LeftArmPoleControlName, new Transform(new Vector3(0.35f, 1.35f, 0.6f), Quaternion.Identity, Vector3.One));

        // Pure FK (blend = 0): hand stays at rest pose.
        rig.SetControlFloat(BipedRigModule.LeftArmIKBlendControlName, 0f);
        rig.Hierarchy.ResetBonesToInitialPose();
        rig.Evaluate(1f / 60f);
        Vector3 fkHandPos = rig.Hierarchy.GetBoneGlobalTransform(7).Position;
        Assert.True(Vector3.Distance(restHandPos, fkHandPos) < 1e-3f);

        // Full IK (blend = 1): hand reaches ikTargetPos and elbow bends toward pole (+Z).
        rig.SetControlFloat(BipedRigModule.LeftArmIKBlendControlName, 1f);
        rig.Hierarchy.ResetBonesToInitialPose();
        rig.Evaluate(1f / 60f);
        Vector3 ikHandPos = rig.Hierarchy.GetBoneGlobalTransform(7).Position;
        Vector3 elbowBack = rig.Hierarchy.GetBoneGlobalTransform(6).Position;
        Assert.True(Vector3.Distance(ikTargetPos, ikHandPos) < 1e-2f, $"Expected hand near {ikTargetPos}, got {ikHandPos}");

        // Move pole control to -Z and verify elbow flips toward -Z.
        rig.SetControlGlobalTransform(BipedRigModule.LeftArmPoleControlName, new Transform(new Vector3(0.35f, 1.35f, -0.8f), Quaternion.Identity, Vector3.One));
        rig.Hierarchy.ResetBonesToInitialPose();
        rig.Evaluate(1f / 60f);
        Vector3 elbowFront = rig.Hierarchy.GetBoneGlobalTransform(6).Position;
        Assert.True(elbowFront.Z < elbowBack.Z - 0.05f, $"Expected pole flip: elbowBack.Z={elbowBack.Z}, elbowFront.Z={elbowFront.Z}");

        // 2. Forearm twist distribution: two twist bones receive progressive fractions of wrist twist.
        Quaternion twist0 = rig.Hierarchy.GetBoneLocalTransform(8).Rotation;
        Quaternion twist1 = rig.Hierarchy.GetBoneLocalTransform(9).Rotation;
        float angle0 = Quaternion.Identity.AngleRadians(twist0);
        float angle1 = Quaternion.Identity.AngleRadians(twist1);
        Assert.True(angle0 > 0.05f, $"Expected non-zero twist on forearm twist 0, got {angle0}");
        Assert.True(angle1 > angle0 + 0.05f, $"Expected progressive twist distribution: angle0={angle0}, angle1={angle1}");

        // 3. Space-switching ParentConstraintNode: Pelvis -> Chest -> World.
        Vector3 pelvisPos = rig.Hierarchy.GetBoneGlobalTransform(0).Position;
        Vector3 swordInPelvis = rig.Hierarchy.GetGlobalTransform(RigElementKey.Null("Sword_NULL")).Position;
        Assert.True(Vector3.Distance(pelvisPos + new Vector3(0.2f, 0f, 0f), swordInPelvis) < 1e-3f);

        swordSpaceNode.SetSourceWeight(1, 0f);
        swordSpaceNode.SetSourceWeight(2, 1f);
        rig.Evaluate(1f / 60f);
        Transform chestGlobal = rig.Hierarchy.GetBoneGlobalTransform(3);
        Vector3 expectedChestSword = chestGlobal.Position + Vector3.Transform(new Vector3(0f, 0.1f, -0.3f), chestGlobal.Rotation);
        Vector3 swordInChest = rig.Hierarchy.GetGlobalTransform(RigElementKey.Null("Sword_NULL")).Position;
        Assert.True(Vector3.Distance(expectedChestSword, swordInChest) < 1e-3f);

        swordSpaceNode.SetSourceWeight(2, 0f);
        swordSpaceNode.SetSourceWeight(0, 1f);
        rig.Evaluate(1f / 60f);
        Vector3 swordInWorld = rig.Hierarchy.GetGlobalTransform(RigElementKey.Null("Sword_NULL")).Position;
        Assert.True(Vector3.Distance(new Vector3(5f, 0f, 0f), swordInWorld) < 1e-3f);

        // 4. Backward-solve control baking: import a shifted pose, bake controls, verify controls snapped to bones.
        var bakedPose = new SkeletonPose(skeleton);
        bakedPose.LocalPositions[0] = new Vector3(1.2f, 1.05f, -0.4f);
        rig.Hierarchy.ImportFromPose(bakedPose);
        Vector3 expectedBakedLeftFoot = rig.Hierarchy.GetBoneGlobalTransform(15).Position;

        rig.EvaluateBackwards();

        Vector3 bakedPelvisCtrl = rig.Hierarchy.GetGlobalTransform(RigElementKey.Control(BipedRigModule.PelvisControlName)).Position;
        Vector3 bakedFootCtrl = rig.Hierarchy.GetGlobalTransform(RigElementKey.Control(BipedRigModule.LeftFootControlName)).Position;
        Assert.True(Vector3.Distance(new Vector3(1.2f, 1.05f, -0.4f), bakedPelvisCtrl) < 1e-4f);
        Assert.True(Vector3.Distance(expectedBakedLeftFoot, bakedFootCtrl) < 1e-4f);

        // Export pose roundtrip.
        var outPose = new SkeletonPose(skeleton);
        rig.Hierarchy.ExportToPose(outPose);
        Assert.True(Vector3.Distance(bakedPose.LocalPositions[0], outPose.LocalPositions[0]) < 1e-4f);
    }

    [Fact]
    public void QuadrupedRig_FourLegFullBodyIK_UnevenGround_SplineSpineAndTail_AndHeadAim()
    {
        AibouSkeleton skeleton = CreateQuadrupedSkeleton();
        var rig = new ControlRig(skeleton);

        var quadruped = new QuadrupedRigModule
        {
            RootBoneIndex = 0,
            SpineBoneIndices = [1, 2, 3],
            HeadBoneIndex = 4,
            TailBoneIndices = [5, 6, 7],
            FrontLeftPawBoneIndex = 10,
            FrontRightPawBoneIndex = 13,
            BackLeftPawBoneIndex = 16,
            BackRightPawBoneIndex = 19,
        };
        rig.AddModule(quadruped);

        // Place 4 paws on uneven ground heights.
        Vector3 flTarget = new(-0.25f, 0.15f, -0.5f);
        Vector3 frTarget = new(0.25f, 0.05f, -0.5f);
        Vector3 blTarget = new(-0.25f, 0.0f, 0.45f);
        Vector3 brTarget = new(0.25f, 0.12f, 0.45f);

        rig.SetControlGlobalTransform(QuadrupedRigModule.FrontLeftPawControlName, new Transform(flTarget, Quaternion.Identity, Vector3.One));
        rig.SetControlGlobalTransform(QuadrupedRigModule.FrontRightPawControlName, new Transform(frTarget, Quaternion.Identity, Vector3.One));
        rig.SetControlGlobalTransform(QuadrupedRigModule.BackLeftPawControlName, new Transform(blTarget, Quaternion.Identity, Vector3.One));
        rig.SetControlGlobalTransform(QuadrupedRigModule.BackRightPawControlName, new Transform(brTarget, Quaternion.Identity, Vector3.One));

        // Curve the tail upward and to the right.
        rig.SetControlGlobalTransform(QuadrupedRigModule.TailMidControlName, new Transform(new Vector3(0.15f, 0.9f, 0.75f), Quaternion.Identity, Vector3.One));
        rig.SetControlGlobalTransform(QuadrupedRigModule.TailTipControlName, new Transform(new Vector3(0.35f, 1.15f, 1.0f), Quaternion.Identity, Vector3.One));

        // Aim head to the right-up.
        Vector3 headAimPos = new(1.2f, 1.3f, -1.6f);
        rig.SetControlGlobalTransform(QuadrupedRigModule.HeadAimControlName, new Transform(headAimPos, Quaternion.Identity, Vector3.One));

        rig.Evaluate(1f / 60f);

        // All 4 paws should converge closely toward their uneven ground targets.
        Assert.True(Vector3.Distance(flTarget, rig.Hierarchy.GetBoneGlobalTransform(10).Position) < 0.12f);
        Assert.True(Vector3.Distance(frTarget, rig.Hierarchy.GetBoneGlobalTransform(13).Position) < 0.12f);
        Assert.True(Vector3.Distance(blTarget, rig.Hierarchy.GetBoneGlobalTransform(16).Position) < 0.12f);
        Assert.True(Vector3.Distance(brTarget, rig.Hierarchy.GetBoneGlobalTransform(19).Position) < 0.12f);

        // Tail tip moved upward (from 0.75) and to +X (from 0) along the non-stretching spline.
        Vector3 tailTipPos = rig.Hierarchy.GetBoneGlobalTransform(7).Position;
        Assert.True(tailTipPos.X > 0.1f && tailTipPos.Y > 0.85f, $"Expected tail tip raised to +X/+Y, got {tailTipPos}");

        // Head forward (-Z) rotated toward headAimPos (+X).
        Transform headGlobal = rig.Hierarchy.GetBoneGlobalTransform(4);
        Vector3 headFwd = Vector3.Transform(-Vector3.UnitZ, headGlobal.Rotation);
        Assert.True(headFwd.X > 0.3f, $"Expected head aiming toward +X, got forward {headFwd}");
    }

    [Fact]
    public void ToonRig_RubberHoseSpline_VolumePreservingSquashStretch_AndSpringBounce()
    {
        AibouSkeleton skeleton = CreateToonLimbSkeleton(segmentCount: 5, segmentLength: 0.25f);
        var rig = new ControlRig(skeleton);

        var toon = new ToonLimbRigModule
        {
            LimbName = "RubberArm",
            BoneIndices = [0, 1, 2, 3, 4],
            StretchAxis = Vector3.UnitY,
            SpringFrequency = 22f,
            SpringDamping = 0.25f,
        };
        rig.AddModule(toon);

        // Prime spring on frame 0 at rest pose.
        rig.Evaluate(1f / 60f);

        // Stretch the rubber-hose arm to ~1.8x rest length with a curved mid-control.
        rig.SetControlGlobalTransform(toon.StartControlName, new Transform(Vector3.Zero, Quaternion.Identity, Vector3.One));
        rig.SetControlGlobalTransform(toon.MidControlName, new Transform(new Vector3(0.45f, 0.9f, 0f), Quaternion.Identity, Vector3.One));
        rig.SetControlGlobalTransform(toon.EndControlName, new Transform(new Vector3(0f, 1.8f, 0f), Quaternion.Identity, Vector3.One));

        float maxOvershootY = 0f;
        for (int frame = 0; frame < 60; frame++)
        {
            rig.Evaluate(1f / 60f);
            float tipY = rig.Hierarchy.GetBoneGlobalTransform(4).Position.Y;
            if (tipY > maxOvershootY)
            {
                maxOvershootY = tipY;
            }
        }

        // Rubber-hose mid bone should curve toward +X.
        Vector3 midBonePos = rig.Hierarchy.GetBoneGlobalTransform(2).Position;
        Assert.True(midBonePos.X > 0.15f, $"Expected rubber-hose curve toward +X, got {midBonePos}");

        // Volume preservation: sx * sy * sz ≈ 1.0 on every bone, and axial Y > 1.3 (stretched).
        for (int i = 0; i < 5; i++)
        {
            Vector3 scale = rig.Hierarchy.GetBoneLocalTransform(i).Scale;
            float volume = scale.X * scale.Y * scale.Z;
            Assert.True(scale.Y > 1.3f, $"Expected stretched axial scale > 1.3, got {scale.Y}");
            Assert.Equal(1f, volume, precision: 4);
        }

        // Underdamped spring should overshoot target Y = 1.8f during bounce!
        Assert.True(maxOvershootY > 1.85f, $"Expected underdamped spring bounce overshoot > 1.85, got {maxOvershootY}");

        // Squash the limb to ~0.5x rest length and re-verify volume preservation.
        rig.SetControlGlobalTransform(toon.MidControlName, new Transform(new Vector3(0.05f, 0.25f, 0f), Quaternion.Identity, Vector3.One));
        rig.SetControlGlobalTransform(toon.EndControlName, new Transform(new Vector3(0f, 0.5f, 0f), Quaternion.Identity, Vector3.One));
        rig.Evaluate(1f / 60f);

        Vector3 squashedScale = rig.Hierarchy.GetBoneLocalTransform(2).Scale;
        Assert.True(squashedScale.Y < 0.7f, $"Expected squashed axial scale < 0.7, got {squashedScale.Y}");
        Assert.Equal(1f, squashedScale.X * squashedScale.Y * squashedScale.Z, precision: 4);
    }

    [Fact]
    public void ControlRig_Evaluate_IsZeroAllocationInSteadyState()
    {
        // Build all 3 rig archetypes and verify 0 B steady-state allocation across Evaluate + Import/Export + Backward solve.
        AibouSkeleton bipedSkel = CreateBipedSkeleton();
        var bipedRig = new ControlRig(bipedSkel);
        bipedRig.AddModule(new BipedRigModule
        {
            PelvisBoneIndex = 0,
            SpineBoneIndices = [1, 2, 3],
            HeadBoneIndex = 4,
            LeftUpperArmBoneIndex = 5,
            LeftLowerArmBoneIndex = 6,
            LeftHandBoneIndex = 7,
            LeftForearmTwistBoneIndices = [8, 9],
            RightUpperArmBoneIndex = 10,
            RightLowerArmBoneIndex = 11,
            RightHandBoneIndex = 12,
            LeftUpperLegBoneIndex = 13,
            LeftLowerLegBoneIndex = 14,
            LeftFootBoneIndex = 15,
            RightUpperLegBoneIndex = 16,
            RightLowerLegBoneIndex = 17,
            RightFootBoneIndex = 18,
        });
        var bipedPose = new SkeletonPose(bipedSkel);

        AibouSkeleton quadSkel = CreateQuadrupedSkeleton();
        var quadRig = new ControlRig(quadSkel);
        quadRig.AddModule(new QuadrupedRigModule
        {
            RootBoneIndex = 0,
            SpineBoneIndices = [1, 2, 3],
            HeadBoneIndex = 4,
            TailBoneIndices = [5, 6, 7],
            FrontLeftPawBoneIndex = 10,
            FrontRightPawBoneIndex = 13,
            BackLeftPawBoneIndex = 16,
            BackRightPawBoneIndex = 19,
        });

        AibouSkeleton toonSkel = CreateToonLimbSkeleton(5, 0.25f);
        var toonRig = new ControlRig(toonSkel);
        toonRig.AddModule(new ToonLimbRigModule
        {
            LimbName = "ToonArm",
            BoneIndices = [0, 1, 2, 3, 4],
        });

        AllocationGate.AssertZeroAllocation(() =>
        {
            bipedRig.Hierarchy.ImportFromPose(bipedPose);
            bipedRig.Evaluate(1f / 60f);
            bipedRig.Hierarchy.ExportToPose(bipedPose);
            bipedRig.EvaluateBackwards();

            quadRig.Evaluate(1f / 60f);
            toonRig.Evaluate(1f / 60f);
        });
    }

    private static AibouSkeleton CreateBipedSkeleton() => new()
    {
        Name = "TestBiped",
        HeadBoneIndex = 4,
        Joints =
        [
            Joint("Pelvis", -1, new Vector3(0f, 1.0f, 0f)),           // 0
            Joint("Spine1", 0, new Vector3(0f, 0.15f, 0f)),           // 1
            Joint("Spine2", 1, new Vector3(0f, 0.15f, 0f)),           // 2
            Joint("Chest", 2, new Vector3(0f, 0.15f, 0f)),            // 3
            Joint("Head", 3, new Vector3(0f, 0.2f, 0f)),              // 4
            Joint("LeftUpperArm", 3, new Vector3(0.2f, 0.05f, 0f)),   // 5
            Joint("LeftLowerArm", 5, new Vector3(0.3f, 0f, 0f)),      // 6
            Joint("LeftHand", 6, new Vector3(0.28f, 0f, 0f)),         // 7
            Joint("LeftForearmTwist0", 6, new Vector3(0.09f, 0f, 0f)),// 8
            Joint("LeftForearmTwist1", 6, new Vector3(0.18f, 0f, 0f)),// 9
            Joint("RightUpperArm", 3, new Vector3(-0.2f, 0.05f, 0f)), // 10
            Joint("RightLowerArm", 10, new Vector3(-0.3f, 0f, 0f)),   // 11
            Joint("RightHand", 11, new Vector3(-0.28f, 0f, 0f)),      // 12
            Joint("LeftUpperLeg", 0, new Vector3(0.1f, -0.05f, 0f)),  // 13
            Joint("LeftLowerLeg", 13, new Vector3(0f, -0.45f, 0f)),   // 14
            Joint("LeftFoot", 14, new Vector3(0f, -0.45f, 0f)),       // 15
            Joint("RightUpperLeg", 0, new Vector3(-0.1f, -0.05f, 0f)),// 16
            Joint("RightLowerLeg", 16, new Vector3(0f, -0.45f, 0f)),  // 17
            Joint("RightFoot", 17, new Vector3(0f, -0.45f, 0f)),      // 18
        ],
    };

    private static AibouSkeleton CreateQuadrupedSkeleton() => new()
    {
        Name = "TestQuadruped",
        HeadBoneIndex = 4,
        Joints =
        [
            Joint("Root", -1, new Vector3(0f, 0.7f, 0f)),             // 0
            Joint("Spine1", 0, new Vector3(0f, 0f, -0.2f)),           // 1
            Joint("Spine2", 1, new Vector3(0f, 0f, -0.2f)),           // 2
            Joint("Chest", 2, new Vector3(0f, 0f, -0.2f)),            // 3
            Joint("Head", 3, new Vector3(0f, 0.15f, -0.25f)),         // 4
            Joint("Tail1", 0, new Vector3(0f, 0.05f, 0.25f)),         // 5
            Joint("Tail2", 5, new Vector3(0f, 0f, 0.25f)),            // 6
            Joint("Tail3", 6, new Vector3(0f, 0f, 0.25f)),            // 7
            // Front-Left leg (8, 9, 10)
            Joint("FL_Upper", 3, new Vector3(-0.2f, -0.05f, 0f)),     // 8
            Joint("FL_Lower", 8, new Vector3(0f, -0.32f, 0.08f)),     // 9
            Joint("FL_Paw", 9, new Vector3(0f, -0.33f, -0.08f)),      // 10
            // Front-Right leg (11, 12, 13)
            Joint("FR_Upper", 3, new Vector3(0.2f, -0.05f, 0f)),      // 11
            Joint("FR_Lower", 11, new Vector3(0f, -0.32f, 0.08f)),    // 12
            Joint("FR_Paw", 12, new Vector3(0f, -0.33f, -0.08f)),     // 13
            // Back-Left leg (14, 15, 16)
            Joint("BL_Upper", 0, new Vector3(-0.2f, -0.05f, 0.35f)),  // 14
            Joint("BL_Lower", 14, new Vector3(0f, -0.32f, -0.08f)),   // 15
            Joint("BL_Paw", 15, new Vector3(0f, -0.33f, 0.08f)),      // 16
            // Back-Right leg (17, 18, 19)
            Joint("BR_Upper", 0, new Vector3(0.2f, -0.05f, 0.35f)),   // 17
            Joint("BR_Lower", 17, new Vector3(0f, -0.32f, -0.08f)),   // 18
            Joint("BR_Paw", 18, new Vector3(0f, -0.33f, 0.08f)),      // 19
        ],
    };

    private static AibouSkeleton CreateToonLimbSkeleton(int segmentCount, float segmentLength)
    {
        var joints = new SkeletonJoint[segmentCount];
        for (int i = 0; i < segmentCount; i++)
        {
            joints[i] = Joint(
                $"ToonSeg{i}",
                i - 1,
                i == 0 ? Vector3.Zero : new Vector3(0f, segmentLength, 0f));
        }

        return new AibouSkeleton
        {
            Name = "TestToonLimb",
            Joints = joints,
        };
    }

    private static SkeletonJoint Joint(string name, int parentIndex, Vector3 restPos) => new()
    {
        Name = name,
        ParentIndex = parentIndex,
        RestLocalTransform = new Transform(restPos, Quaternion.Identity, Vector3.One),
    };
}
