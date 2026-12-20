using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.Humanoid;
using Aibou.Animation.IK;
using Aibou.Animation.Procedural;
using Aibou.Animation.Spring;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AnimationAdvancedTests
{
    [Fact]
    public void BlendTree1D_SortsThresholdsAndInterpolatesPoses()
    {
        // Supply unsorted thresholds to verify sorting.
        var tree = new BlendTree1D(
        [
            new BlendTree1DNode(6f, 2),
            new BlendTree1DNode(0f, 0),
            new BlendTree1DNode(2f, 1),
        ]);

        tree.Evaluate(-1f, out int i0, out int i1, out float w);
        Assert.Equal(0, i0);
        Assert.Equal(0, i1);
        Assert.Equal(0f, w, precision: 5);

        tree.Evaluate(1f, out i0, out i1, out w);
        Assert.Equal(0, i0);
        Assert.Equal(1, i1);
        Assert.Equal(0.5f, w, precision: 5);

        tree.Evaluate(4f, out i0, out i1, out w);
        Assert.Equal(1, i0);
        Assert.Equal(2, i1);
        Assert.Equal(0.5f, w, precision: 5);

        tree.Evaluate(10f, out i0, out i1, out w);
        Assert.Equal(2, i0);
        Assert.Equal(2, i1);
        Assert.Equal(0f, w, precision: 5);

        var poses = new[]
        {
            CreateSingleJointPose(new Vector3(0f, 0f, 0f), Quaternion.Identity),
            CreateSingleJointPose(new Vector3(2f, 0f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f)),
            CreateSingleJointPose(new Vector3(6f, 0f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI)),
        };

        var dst = new SkeletonPose(1);
        tree.EvaluatePose(1f, poses, dst);
        Assert.Equal(1f, dst.LocalPositions[0].X, precision: 4);
        Assert.Equal(MathF.PI * 0.25f, Quaternion.Identity.AngleRadians(dst.LocalRotations[0]), precision: 3);
    }

    [Fact]
    public void BlendTree2D_ComputesInverseDistanceWeightsAndBlendsPoses()
    {
        var tree = new BlendTree2D(
        [
            new BlendTree2DNode(new Vector2(0f, 1f), 0),  // Forward
            new BlendTree2DNode(new Vector2(0f, -1f), 1), // Backward
            new BlendTree2DNode(new Vector2(-1f, 0f), 2), // Left
            new BlendTree2DNode(new Vector2(1f, 0f), 3),  // Right
        ]);

        Span<float> weights = stackalloc float[4];

        // Exact sample match yields weight 1 on that node.
        tree.ComputeWeights(new Vector2(1f, 0f), weights);
        Assert.Equal(0f, weights[0], precision: 5);
        Assert.Equal(0f, weights[1], precision: 5);
        Assert.Equal(0f, weights[2], precision: 5);
        Assert.Equal(1f, weights[3], precision: 5);

        // Origin is equidistant to all 4 cardinal nodes -> 0.25 each.
        tree.ComputeWeights(Vector2.Zero, weights);
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(0.25f, weights[i], precision: 5);
        }

        var poses = new[]
        {
            CreateSingleJointPose(new Vector3(0f, 0f, -1f), Quaternion.Identity),
            CreateSingleJointPose(new Vector3(0f, 0f, 1f), Quaternion.Identity),
            CreateSingleJointPose(new Vector3(-1f, 0f, 0f), Quaternion.Identity),
            CreateSingleJointPose(new Vector3(1f, 0f, 0f), Quaternion.Identity),
        };

        var dst = new SkeletonPose(1);
        tree.EvaluatePose(Vector2.Zero, poses, weights, dst);
        Assert.True(dst.LocalPositions[0].NearlyEquals(Vector3.Zero, 1e-4f));
    }

    [Fact]
    public void BoneMaskAndPoseBlender_SupportSubtreeMaskingOverrideAndAdditiveBlending()
    {
        // Skeleton: 0=Hips -> 1=Spine -> 2=Chest -> 3=Head, 0=Hips -> 4=LeftLeg
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint { Name = "Hips", ParentIndex = -1 },
                new SkeletonJoint { Name = "Spine", ParentIndex = 0 },
                new SkeletonJoint { Name = "Chest", ParentIndex = 1 },
                new SkeletonJoint { Name = "Head", ParentIndex = 2 },
                new SkeletonJoint { Name = "LeftLeg", ParentIndex = 0 },
            ],
        };

        var upperBodyMask = new BoneMask(5, defaultWeight: 0f);
        upperBodyMask.SetSubtreeWeight(skeleton, rootJoint: 1, weight: 1f);

        Assert.Equal(0f, upperBodyMask.GetWeight(0));
        Assert.Equal(1f, upperBodyMask.GetWeight(1));
        Assert.Equal(1f, upperBodyMask.GetWeight(2));
        Assert.Equal(1f, upperBodyMask.GetWeight(3));
        Assert.Equal(0f, upperBodyMask.GetWeight(4));

        var basePose = new SkeletonPose(5);
        var overridePose = new SkeletonPose(5);
        for (int i = 0; i < 5; i++)
        {
            basePose.LocalPositions[i] = new Vector3(0f, i, 0f);
            overridePose.LocalPositions[i] = new Vector3(10f, i, 0f);
        }

        var dst = new SkeletonPose(5);
        PoseBlender.BlendOverride(basePose, overridePose, 1f, dst, upperBodyMask);
        Assert.Equal(0f, dst.LocalPositions[0].X, precision: 5);
        Assert.Equal(10f, dst.LocalPositions[1].X, precision: 5);
        Assert.Equal(10f, dst.LocalPositions[2].X, precision: 5);
        Assert.Equal(10f, dst.LocalPositions[3].X, precision: 5);
        Assert.Equal(0f, dst.LocalPositions[4].X, precision: 5);

        // Additive blending: base (+30° Y) + (add (+50° Y) - ref (+20° Y)) * 0.5 == +45° Y
        var refPose = new SkeletonPose(5);
        var addPose = new SkeletonPose(5);
        basePose.LocalRotations[2] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 30f * Mathf.Deg2Rad);
        refPose.LocalRotations[2] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 20f * Mathf.Deg2Rad);
        addPose.LocalRotations[2] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 50f * Mathf.Deg2Rad);

        PoseBlender.BlendAdditive(basePose, addPose, refPose, weight: 0.5f, dst, upperBodyMask);
        Quaternion expected = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 45f * Mathf.Deg2Rad);
        Assert.True(dst.LocalRotations[2].AngleRadians(expected) < 1e-3f);
    }

    [Fact]
    public void AnimationStateMachine_CrossFadesAndCompletesTransition()
    {
        var sm = new AnimationStateMachine();
        AnimationState idle = sm.AddState("Idle", clipIndex: 0);
        AnimationState run = sm.AddState("Run", clipIndex: 1, speed: 1.5f);

        Assert.Equal(0, idle.StateIndex);
        Assert.Equal(1, run.StateIndex);
        Assert.Equal(0, sm.ActiveStateIndex);
        Assert.False(sm.IsTransitioning);

        sm.CrossFadeTo("Run", durationSeconds: 0.4f);
        Assert.True(sm.IsTransitioning);
        Assert.Equal(1, sm.ActiveStateIndex);
        Assert.Equal(0, sm.PreviousStateIndex);

        sm.Update(0.2f, out int active, out int prev, out float alpha);
        Assert.Equal(1, active);
        Assert.Equal(0, prev);
        Assert.Equal(0.5f, alpha, precision: 4);
        Assert.Equal(0.3f, sm.ActiveStateTime, precision: 4);

        sm.Update(0.25f, out active, out prev, out alpha);
        Assert.Equal(1, active);
        Assert.Equal(-1, prev);
        Assert.Equal(1f, alpha, precision: 4);
        Assert.False(sm.IsTransitioning);
    }

    [Fact]
    public void TwoBoneIKSolver_DeepChainIncludesDistantRootOffset()
    {
        var joints = new SkeletonJoint[131];
        for (int i = 0; i < joints.Length; i++)
        {
            Vector3 offset = i == 0 ? new Vector3(10, 2, 0) : i >= 129 ? -Vector3.UnitY : Vector3.Zero;
            joints[i] = new SkeletonJoint
            {
                Name = $"Joint{i}",
                ParentIndex = i - 1,
                RestLocalTransform = new Transform(offset, Quaternion.Identity, Vector3.One),
            };
        }
        var skeleton = new AibouSkeleton { Joints = joints };
        var pose = new SkeletonPose(skeleton);
        Vector3 target = new(10f, 0.6f, -0.4f);
        TwoBoneIKSolver.SolveInPose(pose, skeleton, 128, 129, 130, target, new Vector3(10f, 1.3f, -2f));
        var positions = new Vector3[joints.Length];
        pose.ComputeGlobalPose(skeleton, positions, new Quaternion[joints.Length]);
        Assert.True(Vector3.Distance(positions[130], target) < 1e-3f);
    }

    [Fact]
    public void TwoBoneIKSolver_ReachesTargetAlignsPolePlaneAndHandlesUnreachableStretchWithoutNaN()
    {
        // Build a 3-joint leg: 0=Hip(0,2,0) -> 1=Knee(0,1,0) -> 2=Ankle(0,0,0), each segment length = 1.0
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint { Name = "Hip", ParentIndex = -1, RestLocalTransform = new Transform(new Vector3(0f, 2f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = "Knee", ParentIndex = 0, RestLocalTransform = new Transform(new Vector3(0f, -1f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = "Ankle", ParentIndex = 1, RestLocalTransform = new Transform(new Vector3(0f, -1f, 0f), Quaternion.Identity, Vector3.One) },
            ],
        };

        var pose = new SkeletonPose(skeleton);
        Vector3 target = new(0f, 0.6f, -0.4f);
        Vector3 pole = new(0f, 1.3f, -2f); // Bend knee forward (-Z)

        TwoBoneIKSolver.SolveInPose(pose, skeleton, 0, 1, 2, target, pole, weight: 1f);

        Span<Vector3> globalPos = stackalloc Vector3[3];
        Span<Quaternion> globalRot = stackalloc Quaternion[3];
        pose.ComputeGlobalPose(skeleton, globalPos, globalRot);

        // Exact end-effector reach (< 1e-3)
        float tipError = Vector3.Distance(globalPos[2], target);
        Assert.True(tipError < 1e-3f, $"Expected tip error < 1e-3, got {tipError}");

        // Pole-vector plane alignment: knee bends toward -Z (same half-space as pole) and lies on the X=0 plane.
        Assert.True(MathF.Abs(globalPos[1].X) < 1e-3f);
        Assert.True(globalPos[1].Z < globalPos[0].Z);

        // Unreachable stretch target should clamp smoothly without NaN.
        pose.ResetToBindPose(skeleton);
        Vector3 unreachableTarget = new(0f, -10f, 0f);
        TwoBoneIKSolver.SolveInPose(pose, skeleton, 0, 1, 2, unreachableTarget, pole, weight: 1f);
        pose.ComputeGlobalPose(skeleton, globalPos, globalRot);

        Assert.True(float.IsFinite(globalPos[2].X) && float.IsFinite(globalPos[2].Y) && float.IsFinite(globalPos[2].Z));
        Assert.True(MathF.Abs(Vector3.Distance(globalPos[0], globalPos[2]) - 2f) < 1e-3f);
    }

    [Fact]
    public void FabrikIKSolver_ConvergesOnFiveBoneChainAndEnforcesConeClamp()
    {
        // 5-bone chain (6 joints), each bone length = 1.0 (total reach = 5.0)
        Span<Vector3> joints =
        [
            new Vector3(0f, 0f, 0f),
            new Vector3(0f, 1f, 0f),
            new Vector3(0f, 2f, 0f),
            new Vector3(0f, 3f, 0f),
            new Vector3(0f, 4f, 0f),
            new Vector3(0f, 5f, 0f),
        ];
        ReadOnlySpan<float> lengths = [1f, 1f, 1f, 1f, 1f];
        Vector3 target = new(2.5f, 2.0f, -1.5f);

        int iters = FabrikIKSolver.Solve(joints, lengths, target, maxIterations: 30, tolerance: 1e-4f, pinRoot: true);
        Assert.True(iters > 0);
        Assert.True(joints[0].NearlyEquals(Vector3.Zero, 1e-5f));
        Assert.True(Vector3.Distance(joints[5], target) < 1e-3f);

        for (int i = 0; i < lengths.Length; i++)
        {
            Assert.Equal(lengths[i], Vector3.Distance(joints[i], joints[i + 1]), precision: 4);
        }

        // Now verify per-joint angular cone clamp (max 30° per joint).
        Span<Vector3> clampedJoints =
        [
            new Vector3(0f, 0f, 0f),
            new Vector3(0f, 1f, 0f),
            new Vector3(0f, 2f, 0f),
            new Vector3(0f, 3f, 0f),
            new Vector3(0f, 4f, 0f),
            new Vector3(0f, 5f, 0f),
        ];
        float maxCone = 30f * Mathf.Deg2Rad;
        FabrikIKSolver.Solve(clampedJoints, lengths, new Vector3(0.5f, -3f, 0f), maxIterations: 15, tolerance: 1e-4f, pinRoot: true, maxConeAngleRadians: maxCone);

        for (int i = 1; i < lengths.Length; i++)
        {
            Vector3 parentDir = (clampedJoints[i] - clampedJoints[i - 1]).NormalizeSafe(Vector3.UnitY);
            Vector3 childDir = (clampedJoints[i + 1] - clampedJoints[i]).NormalizeSafe(Vector3.UnitY);
            float bendAngle = parentDir.AngleRadians(childDir);
            Assert.True(bendAngle <= maxCone + 1e-3f, $"Joint {i} bend angle {bendAngle} exceeded cone limit {maxCone}");
        }
    }

    [Fact]
    public void LookAtConstraint_AlignsForwardToTargetAndClampsYawPitchLimits()
    {
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint { Name = "Neck", ParentIndex = -1, RestLocalTransform = new Transform(new Vector3(0f, 1.5f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = "Head", ParentIndex = 0, RestLocalTransform = new Transform(new Vector3(0f, 0.2f, 0f), Quaternion.Identity, Vector3.One) },
            ],
        };

        var pose = new SkeletonPose(skeleton);
        var lookAt = new LookAtConstraint
        {
            LocalForwardAxis = -Vector3.UnitZ,
            MaxYawRadians = 45f * Mathf.Deg2Rad,
            MaxPitchRadians = 30f * Mathf.Deg2Rad,
            Weight = 1f,
            SmoothSpeed = 0f,
        };

        // Target within limits: 20° left, 10° up from head at (0, 1.7, 0) looking along -Z.
        Vector3 headPos = new(0f, 1.7f, 0f);
        Vector3 targetDir = Vector3.Normalize(new Vector3(-0.3f, 0.15f, -1f));
        lookAt.Apply(pose, skeleton, jointIndex: 1, headPos + (targetDir * 5f), deltaTimeSeconds: 1f / 60f);

        Vector3 aimedForward = Vector3.Transform(-Vector3.UnitZ, pose.LocalRotations[1]).NormalizeSafe();
        Assert.True(aimedForward.AngleRadians(targetDir) < 1e-3f);

        // Target directly behind (+Z) should be clamped to MaxYawRadians (45°).
        pose.ResetToBindPose(skeleton);
        lookAt.Reset();
        lookAt.Apply(pose, skeleton, jointIndex: 1, headPos + new Vector3(-5f, 0f, 1f), deltaTimeSeconds: 1f / 60f);

        Vector3 clampedForward = Vector3.Transform(-Vector3.UnitZ, pose.LocalRotations[1]).NormalizeSafe();
        float yawFromForward = (-Vector3.UnitZ).AngleRadians(new Vector3(clampedForward.X, 0f, clampedForward.Z).NormalizeSafe());
        Assert.True(yawFromForward <= (45f * Mathf.Deg2Rad) + 1e-3f);
    }

    [Fact]
    public void SpringBoneSolver_SimulatesGravityStiffnessColliderPushOutAndDeterminism()
    {
        // Horizontal hair strand pointing +X at Y=2.0, length=0.5.
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint { Name = "Head", ParentIndex = -1, RestLocalTransform = new Transform(new Vector3(0f, 2f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = "HairRoot", ParentIndex = 0, RestLocalTransform = new Transform(new Vector3(0.1f, 0f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = "HairTip", ParentIndex = 1, RestLocalTransform = new Transform(new Vector3(0.5f, 0f, 0f), Quaternion.Identity, Vector3.One) },
            ],
        };

        var gravityConfig = new SpringBoneJointConfig
        {
            JointIndex = 1,
            Stiffness = 0f,
            Drag = 0.05f,
            GravityPower = 9.81f,
            GravityDirection = -Vector3.UnitY,
            HitRadius = 0.05f,
            BoneLength = 0.5f,
        };

        // 1. Gravity sag: tail drops below head Y=2.0 while preserving exact bone length 0.5.
        var poseGravity = new SkeletonPose(skeleton);
        var solverGravity = new SpringBoneSolver([gravityConfig]);
        for (int f = 0; f < 60; f++)
        {
            solverGravity.Step(1f / 60f, ReadOnlySpan<SpringBoneCollider>.Empty, Vector3.Zero, poseGravity, skeleton, Matrix4x4.Identity);
        }

        Vector3 headWorld = new(0.1f, 2f, 0f);
        Vector3 tailAfterGravity = solverGravity.GetCurrentTailPosition(0);
        Assert.True(tailAfterGravity.Y < 1.65f, $"Expected hair tail to sag under gravity, got Y={tailAfterGravity.Y}");
        Assert.Equal(0.5f, Vector3.Distance(headWorld, tailAfterGravity), precision: 3);

        // 2. Stiffness recovery: strong stiffness pulls tail back toward rest (+X at Y=2.0).
        var stiffConfig = gravityConfig;
        stiffConfig.Stiffness = 200f;
        stiffConfig.GravityPower = 0f;
        stiffConfig.Drag = 0.2f;

        var poseStiff = new SkeletonPose(skeleton);
        var solverStiff = new SpringBoneSolver([stiffConfig]);
        // Apply wind impulse first, then let stiffness recover.
        for (int f = 0; f < 15; f++)
        {
            solverStiff.Step(1f / 60f, ReadOnlySpan<SpringBoneCollider>.Empty, new Vector3(0f, -20f, 0f), poseStiff, skeleton, Matrix4x4.Identity);
        }

        Vector3 deflectedTail = solverStiff.GetCurrentTailPosition(0);
        Assert.True(deflectedTail.Y < 1.95f);

        for (int f = 0; f < 90; f++)
        {
            solverStiff.Step(1f / 60f, ReadOnlySpan<SpringBoneCollider>.Empty, Vector3.Zero, poseStiff, skeleton, Matrix4x4.Identity);
        }

        Vector3 recoveredTail = solverStiff.GetCurrentTailPosition(0);
        Assert.True(recoveredTail.Y > deflectedTail.Y && MathF.Abs(recoveredTail.Y - 2f) < 0.05f);

        // 3. Sphere and capsule collider non-penetration.
        var sphereCollider = SpringBoneCollider.CreateSphere(new Vector3(0.1f, 1.5f, 0f), radius: 0.25f);
        var capsuleCollider = SpringBoneCollider.CreateCapsule(new Vector3(0.3f, 1.4f, -0.2f), new Vector3(0.3f, 1.4f, 0.2f), radius: 0.15f);
        ReadOnlySpan<SpringBoneCollider> colliders = [sphereCollider, capsuleCollider];

        var poseCol = new SkeletonPose(skeleton);
        var solverCol = new SpringBoneSolver([gravityConfig]);
        for (int f = 0; f < 60; f++)
        {
            solverCol.Step(1f / 60f, colliders, Vector3.Zero, poseCol, skeleton, Matrix4x4.Identity);
        }

        Vector3 tailCol = solverCol.GetCurrentTailPosition(0);
        float minSphereDist = sphereCollider.Radius + gravityConfig.HitRadius;
        Assert.True(Vector3.Distance(tailCol, sphereCollider.CenterA) >= minSphereDist - 1e-3f);

        // 4. Determinism: identical runs produce bit-identical results.
        var poseDetA = new SkeletonPose(skeleton);
        var poseDetB = new SkeletonPose(skeleton);
        var solverDetA = new SpringBoneSolver([gravityConfig]);
        var solverDetB = new SpringBoneSolver([gravityConfig]);
        for (int f = 0; f < 30; f++)
        {
            solverDetA.Step(1f / 60f, colliders, new Vector3(0f, 0f, 3f), poseDetA, skeleton, Matrix4x4.Identity);
            solverDetB.Step(1f / 60f, colliders, new Vector3(0f, 0f, 3f), poseDetB, skeleton, Matrix4x4.Identity);
        }

        Assert.Equal(solverDetA.GetCurrentTailPosition(0), solverDetB.GetCurrentTailPosition(0));
        Assert.Equal(poseDetA.LocalRotations[1], poseDetB.LocalRotations[1]);
    }

    [Fact]
    public void VrmaRetargeter_PreservesArmOrientationAndScalesHipsTranslationAcrossRigProportions()
    {
        // Source rig: 1.6m tall (hips at Y = 0.80m); Target rig: 2.2m tall (hips at Y = 1.10m, ratio = 2.2 / 1.6 = 1.375).
        // Also give the target rig a rotated shoulder rest orientation to verify bind-pose delta invariance!
        AibouSkeleton sourceRig = CreateHumanoidRig(scale: 1.6f, shoulderBindRollRadians: 0f);
        AibouSkeleton targetRig = CreateHumanoidRig(scale: 2.2f, shoulderBindRollRadians: 25f * Mathf.Deg2Rad);

        HumanoidAvatarMap sourceMap = HumanoidAvatarMap.BuildFromSkeleton(sourceRig);
        HumanoidAvatarMap targetMap = HumanoidAvatarMap.BuildFromSkeleton(targetRig);
        var retargeter = new VrmaRetargeter(sourceMap, targetMap);

        Assert.Equal(2.2f / 1.6f, retargeter.HipsScaleRatio, precision: 4);

        var sourcePose = new SkeletonPose(sourceRig);
        var targetPose = new SkeletonPose(targetRig);

        // Animate source rig: move hips forward/up and rotate LeftUpperArm down by 60° around Z.
        int srcHips = sourceMap.GetJointIndex(HumanoidBone.Hips);
        int srcArm = sourceMap.GetJointIndex(HumanoidBone.LeftUpperArm);
        sourcePose.LocalPositions[srcHips] = sourceMap.BindHipsPosition + new Vector3(0f, 0.2f, -0.4f);
        Quaternion armDelta = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -60f * Mathf.Deg2Rad);
        sourcePose.LocalRotations[srcArm] = armDelta;

        retargeter.Retarget(sourcePose, targetPose);

        // Verify hips translation delta is scaled by 2.2 / 1.6.
        int tgtHips = targetMap.GetJointIndex(HumanoidBone.Hips);
        Vector3 actualHipsDelta = targetPose.LocalPositions[tgtHips] - targetMap.BindHipsPosition;
        Vector3 expectedHipsDelta = new Vector3(0f, 0.2f, -0.4f) * (2.2f / 1.6f);
        Assert.True(actualHipsDelta.NearlyEquals(expectedHipsDelta, 1e-4f));

        // Verify target arm world direction matches source arm world direction (proportion & rest-frame independent).
        Span<Vector3> srcGlobalPos = stackalloc Vector3[sourceRig.Joints.Length];
        Span<Quaternion> srcGlobalRot = stackalloc Quaternion[sourceRig.Joints.Length];
        sourcePose.ComputeGlobalPose(sourceRig, srcGlobalPos, srcGlobalRot);

        Span<Vector3> tgtGlobalPos = stackalloc Vector3[targetRig.Joints.Length];
        Span<Quaternion> tgtGlobalRot = stackalloc Quaternion[targetRig.Joints.Length];
        targetPose.ComputeGlobalPose(targetRig, tgtGlobalPos, tgtGlobalRot);

        int srcLowerArm = sourceMap.GetJointIndex(HumanoidBone.LeftLowerArm);
        int tgtArm = targetMap.GetJointIndex(HumanoidBone.LeftUpperArm);
        int tgtLowerArm = targetMap.GetJointIndex(HumanoidBone.LeftLowerArm);

        Vector3 srcArmDir = (srcGlobalPos[srcLowerArm] - srcGlobalPos[srcArm]).NormalizeSafe();
        Vector3 tgtArmDir = (tgtGlobalPos[tgtLowerArm] - tgtGlobalPos[tgtArm]).NormalizeSafe();
        Assert.True(srcArmDir.AngleRadians(tgtArmDir) < 1e-3f, $"Expected matching arm directions, angle={srcArmDir.AngleRadians(tgtArmDir)}");
    }

    [Fact]
    public void ProceduralSpringDamperAndFootPlacer_ConvergeAndCompensateUnevenGround()
    {
        // Scalar critically damped spring convergence.
        float value = 0f;
        float vel = 0f;
        for (int i = 0; i < 120; i++)
        {
            ProceduralSpringDamper.Step(ref value, ref vel, target: 1f, angularFrequency: 12f, dampingRatio: 1f, deltaTimeSeconds: 1f / 60f);
        }

        Assert.Equal(1f, value, precision: 3);
        Assert.True(MathF.Abs(vel) < 1e-2f);

        // Vector3 underdamped spring convergence.
        Vector3 v = Vector3.Zero;
        Vector3 vv = Vector3.Zero;
        Vector3 vTarget = new(1f, -2f, 3f);
        for (int i = 0; i < 240; i++)
        {
            ProceduralSpringDamper.Step(ref v, ref vv, vTarget, angularFrequency: 10f, dampingRatio: 0.7f, deltaTimeSeconds: 1f / 60f);
        }

        Assert.True(v.NearlyEquals(vTarget, 1e-2f));

        // Foot stride arc peaks at phase = 0.5 with stepHeight.
        Vector3 start = new(0f, 0f, 0f);
        Vector3 end = new(0f, 0f, -1f);
        Vector3 mid = ProceduralFootPlacer.EvaluateStrideArc(start, end, phase: 0.5f, stepHeight: 0.25f);
        Assert.Equal(0.25f, mid.Y, precision: 4);
        Assert.Equal(-0.5f, mid.Z, precision: 4);

        // Uneven ground pelvis drop: left foot at Y=0.0, right foot on lower stair at Y=-0.3, pelvis at Y=1.0, maxLegReach=1.0 -> drop 0.3m.
        float drop = ProceduralFootPlacer.ComputePelvisDrop(
            leftFootHeight: 0.0f,
            rightFootHeight: -0.3f,
            nominalPelvisHeight: 1.0f,
            maxLegReach: 1.0f,
            maxDrop: 0.5f);
        Assert.Equal(0.3f, drop, precision: 4);

        // Flat ground within reach requires zero drop.
        float flatDrop = ProceduralFootPlacer.ComputePelvisDrop(0f, 0f, 0.95f, 1.0f);
        Assert.Equal(0f, flatDrop, precision: 5);
    }

    [Fact]
    public void AllAnimationSolvers_AllocateZeroBytesInSteadyState()
    {
        AibouSkeleton sourceRig = CreateHumanoidRig(scale: 1.6f, shoulderBindRollRadians: 0f);
        AibouSkeleton targetRig = CreateHumanoidRig(scale: 2.2f, shoulderBindRollRadians: 0f);

        var poseA = new SkeletonPose(sourceRig);
        var poseB = new SkeletonPose(sourceRig);
        var poseRef = new SkeletonPose(sourceRig);
        var poseDst = new SkeletonPose(sourceRig);
        var targetPose = new SkeletonPose(targetRig);
        SkeletonPose[] blendPoses = [poseA, poseB, poseRef];

        var mask = new BoneMask(sourceRig.Joints.Length);
        mask.SetSubtreeWeight(sourceRig, 1, 1f);

        var tree1D = new BlendTree1D([new BlendTree1DNode(0f, 0), new BlendTree1DNode(1f, 1)]);
        var tree2D = new BlendTree2D(
        [
            new BlendTree2DNode(new Vector2(0f, 0f), 0),
            new BlendTree2DNode(new Vector2(1f, 0f), 1),
            new BlendTree2DNode(new Vector2(0f, 1f), 2),
        ]);
        float[] scratch2D = new float[3];

        var sm = new AnimationStateMachine();
        sm.AddState("Idle", 0);
        sm.AddState("Walk", 1);

        var lookAt = new LookAtConstraint { SmoothSpeed = 8f };

        var springConfig = new SpringBoneJointConfig
        {
            JointIndex = 3,
            Stiffness = 50f,
            Drag = 0.2f,
            GravityPower = 9.81f,
            GravityDirection = -Vector3.UnitY,
            HitRadius = 0.05f,
            BoneLength = 0.35f,
        };
        var springSolver = new SpringBoneSolver([springConfig]);
        SpringBoneCollider[] colliders = [SpringBoneCollider.CreateSphere(new Vector3(0f, 1.2f, 0f), 0.2f)];

        var retargeter = new VrmaRetargeter(
            HumanoidAvatarMap.BuildFromSkeleton(sourceRig),
            HumanoidAvatarMap.BuildFromSkeleton(targetRig));

        Vector3[] fabrikJoints =
        [
            new Vector3(0f, 0f, 0f),
            new Vector3(0f, 1f, 0f),
            new Vector3(0f, 2f, 0f),
            new Vector3(0f, 3f, 0f),
        ];
        float[] fabrikLengths = [1f, 1f, 1f];

        float springScalar = 0f;
        float springScalarVel = 0f;
        Vector3 springVec = Vector3.Zero;
        Vector3 springVecVel = Vector3.Zero;

        AllocationGate.AssertZeroAllocation(() =>
        {
            PoseBlender.BlendOverride(poseA, poseB, 0.5f, poseDst, mask);
            PoseBlender.BlendAdditive(poseA, poseB, poseRef, 0.5f, poseDst, mask);
            tree1D.EvaluatePose(0.5f, blendPoses, poseDst);
            tree2D.EvaluatePose(new Vector2(0.3f, 0.4f), blendPoses, scratch2D, poseDst);
            sm.Update(1f / 60f, out _, out _, out _);

            TwoBoneIKSolver.SolveInPose(poseDst, sourceRig, 2, 3, 4, new Vector3(0.4f, 1.1f, -0.3f), new Vector3(0.4f, 1.0f, 0.5f), 1f);
            FabrikIKSolver.Solve(fabrikJoints, fabrikLengths, new Vector3(1.2f, 1.5f, -0.5f), maxIterations: 5, tolerance: 1e-3f, pinRoot: true, maxConeAngleRadians: 0.7f);
            lookAt.Apply(poseDst, sourceRig, 1, new Vector3(0.5f, 1.5f, -3f), 1f / 60f);

            springSolver.Step(1f / 60f, colliders, Vector3.Zero, poseDst, sourceRig, Matrix4x4.Identity);
            retargeter.Retarget(poseDst, targetPose);

            ProceduralSpringDamper.Step(ref springScalar, ref springScalarVel, 1f, 10f, 1f, 1f / 60f);
            ProceduralSpringDamper.Step(ref springVec, ref springVecVel, Vector3.UnitY, 10f, 0.8f, 1f / 60f);
            _ = ProceduralFootPlacer.EvaluateStrideArc(Vector3.Zero, -Vector3.UnitZ, 0.5f, 0.2f);
            _ = ProceduralFootPlacer.ComputePelvisDrop(0f, -0.2f, 1f, 1f);
        });
    }

    private static SkeletonPose CreateSingleJointPose(Vector3 pos, Quaternion rot)
    {
        var pose = new SkeletonPose(1);
        pose.LocalPositions[0] = pos;
        pose.LocalRotations[0] = rot;
        return pose;
    }

    private static AibouSkeleton CreateHumanoidRig(float scale, float shoulderBindRollRadians)
    {
        float hipsY = 0.5f * scale;
        float spineLen = 0.3f * scale;
        float shoulderX = 0.15f * scale;
        float upperArmLen = 0.2f * scale;
        float lowerArmLen = 0.18f * scale;

        Quaternion shoulderRest = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, shoulderBindRollRadians);
        Quaternion upperArmRest = Quaternion.Conjugate(shoulderRest);

        // Counter-rotate upperArmRest so the arm still points straight along +X in world T-pose while its parent has a non-identity bind rotation.
        return new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint
                {
                    Name = "Hips",
                    HumanoidBoneName = "hips",
                    ParentIndex = -1,
                    RestLocalTransform = new Transform(new Vector3(0f, hipsY, 0f), Quaternion.Identity, Vector3.One),
                },
                new SkeletonJoint
                {
                    Name = "Spine",
                    HumanoidBoneName = "spine",
                    ParentIndex = 0,
                    RestLocalTransform = new Transform(new Vector3(0f, spineLen, 0f), Quaternion.Identity, Vector3.One),
                },
                new SkeletonJoint
                {
                    Name = "LeftShoulder",
                    HumanoidBoneName = "leftShoulder",
                    ParentIndex = 1,
                    RestLocalTransform = new Transform(new Vector3(shoulderX, 0f, 0f), shoulderRest, Vector3.One),
                },
                new SkeletonJoint
                {
                    Name = "LeftUpperArm",
                    HumanoidBoneName = "leftUpperArm",
                    ParentIndex = 2,
                    RestLocalTransform = new Transform(new Vector3(0.05f * scale, 0f, 0f), upperArmRest, Vector3.One),
                },
                new SkeletonJoint
                {
                    Name = "LeftLowerArm",
                    HumanoidBoneName = "leftLowerArm",
                    ParentIndex = 3,
                    RestLocalTransform = new Transform(new Vector3(upperArmLen, 0f, 0f), Quaternion.Identity, Vector3.One),
                },
                new SkeletonJoint
                {
                    Name = "LeftHand",
                    HumanoidBoneName = "leftHand",
                    ParentIndex = 4,
                    RestLocalTransform = new Transform(new Vector3(lowerArmLen, 0f, 0f), Quaternion.Identity, Vector3.One),
                },
            ],
        };
    }
}
