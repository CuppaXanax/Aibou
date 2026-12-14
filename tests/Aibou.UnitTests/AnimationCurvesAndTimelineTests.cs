using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.Curves;
using Aibou.Animation.Humanoid;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AnimationCurvesAndTimelineTests
{
    [Fact]
    public void FloatCurve_SupportsStepLinearCubicHermiteAndWrapModes()
    {
        // Unsorted insertion verifies sorted storage.
        var curve = new FloatCurve();
        curve.AddKey(new Keyframe<float>(2f, 10f, InTangent: 0f, OutTangent: 0f, Interpolation: CurveInterpolationMode.Linear));
        curve.AddKey(new Keyframe<float>(0f, 0f, InTangent: 0f, OutTangent: 0f, Interpolation: CurveInterpolationMode.Step));
        curve.AddKey(new Keyframe<float>(1f, 4f, InTangent: 0f, OutTangent: 6f, Interpolation: CurveInterpolationMode.Linear));

        Assert.Equal(3, curve.KeyCount);
        Assert.Equal(2f, curve.Duration, precision: 5);

        // Step segment [0, 1): holds 0 until t == 1.
        Assert.Equal(0f, curve.Evaluate(0f), precision: 5);
        Assert.Equal(0f, curve.Evaluate(0.5f), precision: 5);
        Assert.Equal(0f, curve.Evaluate(0.999f), precision: 5);

        // Linear segment [1, 2]: 4 -> 10.
        Assert.Equal(4f, curve.Evaluate(1f), precision: 5);
        Assert.Equal(7f, curve.Evaluate(1.5f), precision: 5);
        Assert.Equal(10f, curve.Evaluate(2f), precision: 5);

        // Clamp wrap (default).
        Assert.Equal(0f, curve.Evaluate(-5f), precision: 5);
        Assert.Equal(10f, curve.Evaluate(5f), precision: 5);

        // CubicHermite with zero tangents produces classic smoothstep: at u=0.5 -> 0.5, at u=0.25 -> 0.15625.
        var hermite = new FloatCurve(
            [
                new Keyframe<float>(0f, 0f, InTangent: 0f, OutTangent: 0f, Interpolation: CurveInterpolationMode.CubicHermite),
                new Keyframe<float>(2f, 1f, InTangent: 0f, OutTangent: 0f, Interpolation: CurveInterpolationMode.CubicHermite),
            ]);
        Assert.Equal(0.5f, hermite.Evaluate(1f), precision: 5);
        Assert.Equal(0.15625f, hermite.Evaluate(0.5f), precision: 5);

        // CubicHermite with non-zero tangents: p(t) = t on [0, 2] has OutTangent=1, InTangent=1, values 0 -> 2.
        var linearHermite = new FloatCurve(
            [
                new Keyframe<float>(0f, 0f, InTangent: 1f, OutTangent: 1f, Interpolation: CurveInterpolationMode.CubicHermite),
                new Keyframe<float>(2f, 2f, InTangent: 1f, OutTangent: 1f, Interpolation: CurveInterpolationMode.CubicHermite),
            ]);
        Assert.Equal(0.5f, linearHermite.Evaluate(0.5f), precision: 5);
        Assert.Equal(1.5f, linearHermite.Evaluate(1.5f), precision: 5);

        // Loop wrap mode (PreWrap & PostWrap).
        var loopCurve = new FloatCurve(
            [
                new Keyframe<float>(0f, 0f),
                new Keyframe<float>(2f, 20f),
            ],
            preWrap: CurveWrapMode.Loop,
            postWrap: CurveWrapMode.Loop);
        Assert.Equal(5f, loopCurve.Evaluate(2.5f), precision: 4);
        Assert.Equal(15f, loopCurve.Evaluate(-0.5f), precision: 4);

        // PingPong wrap mode (PreWrap & PostWrap).
        var pingPong = new FloatCurve(
            [
                new Keyframe<float>(0f, 0f),
                new Keyframe<float>(2f, 20f),
            ],
            preWrap: CurveWrapMode.PingPong,
            postWrap: CurveWrapMode.PingPong);
        Assert.Equal(15f, pingPong.Evaluate(2.5f), precision: 4);
        Assert.Equal(5f, pingPong.Evaluate(3.5f), precision: 4);
        Assert.Equal(5f, pingPong.Evaluate(-0.5f), precision: 4);

        loopCurve.Clear();
        Assert.Equal(0, loopCurve.KeyCount);
        Assert.Equal(0f, loopCurve.Evaluate(1f), precision: 5);
    }

    [Fact]
    public void VectorAndQuaternionCurves_InterpolateAccuratelyWithShortestPathSlerp()
    {
        var v2 = new Vector2Curve(
            [
                new Keyframe<Vector2>(0f, new Vector2(0f, 10f)),
                new Keyframe<Vector2>(1f, new Vector2(100f, 30f)),
            ]);
        Assert.True(v2.Evaluate(0.25f).NearlyEquals(new Vector2(25f, 15f), 1e-4f));

        var v3 = new Vector3Curve(
            [
                new Keyframe<Vector3>(0f, new Vector3(0f, 0f, 0f), Vector3.Zero, Vector3.Zero, CurveInterpolationMode.CubicHermite),
                new Keyframe<Vector3>(1f, new Vector3(2f, 4f, 6f), Vector3.Zero, Vector3.Zero, CurveInterpolationMode.CubicHermite),
            ]);
        Assert.True(v3.Evaluate(0.5f).NearlyEquals(new Vector3(1f, 2f, 3f), 1e-4f));

        var v4 = new Vector4Curve(
            [
                new Keyframe<Vector4>(0f, new Vector4(1f, 0f, 0f, 0f)),
                new Keyframe<Vector4>(1f, new Vector4(0f, 1f, 0.5f, 1f)),
            ]);
        Assert.True(Vector4.Distance(v4.Evaluate(0.5f), new Vector4(0.5f, 0.5f, 0.25f, 0.5f)) < 1e-4f);

        // Quaternion shortest-path slerp: negate the second quaternion so Dot(q0, q1) < 0.
        Quaternion qStart = Quaternion.Identity;
        Quaternion qEnd = -Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f); // Equivalent to +90 deg Y, opposite hemisphere.
        Assert.True(Quaternion.Dot(qStart, qEnd) < 0f);

        var qCurve = new QuaternionCurve(
            [
                new Keyframe<Quaternion>(0f, qStart, default, default, CurveInterpolationMode.Linear),
                new Keyframe<Quaternion>(1f, qEnd, default, default, CurveInterpolationMode.Linear),
            ]);

        Quaternion qMid = qCurve.Evaluate(0.5f);
        Quaternion expectedMid = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.25f);
        Assert.True(qMid.AngleRadians(expectedMid) < 1e-3f, $"Expected shortest-path +45 deg Y, angle diff={qMid.AngleRadians(expectedMid)}");

        // Smooth normalized Hermite quaternion curve.
        var qSmooth = new QuaternionCurve(
            [
                new Keyframe<Quaternion>(0f, qStart, default, default, CurveInterpolationMode.CubicHermite),
                new Keyframe<Quaternion>(1f, qEnd, default, default, CurveInterpolationMode.CubicHermite),
            ]);
        Quaternion qSmoothMid = qSmooth.Evaluate(0.5f);
        Assert.True(MathF.Abs(qSmoothMid.Length() - 1f) < 1e-4f);
        Assert.True(qSmoothMid.AngleRadians(expectedMid) < 1e-3f);
    }

    [Fact]
    public void AnimationTimelineAndPlayer_FireCuesAcrossForwardAndLoopWrapAndSampleIndexedTracks()
    {
        var timeline = new AnimationTimeline { WrapMode = CurveWrapMode.Clamp };

        var emissiveCurve = new FloatCurve(
            [
                new Keyframe<float>(0f, 0f),
                new Keyframe<float>(1f, 2f),
                new Keyframe<float>(2f, 0f),
            ]);
        var uiOffsetCurve = new Vector2Curve(
            [
                new Keyframe<Vector2>(0f, new Vector2(0f, 0f)),
                new Keyframe<Vector2>(2f, new Vector2(200f, 100f)),
            ]);
        var tintCurve = new Vector4Curve(
            [
                new Keyframe<Vector4>(0f, new Vector4(1f, 1f, 1f, 0f)),
                new Keyframe<Vector4>(2f, new Vector4(1f, 0.5f, 0.25f, 1f)),
            ]);

        int emissiveIdx = timeline.AddFloatTrack("shader.emissiveIntensity", emissiveCurve);
        int uiOffsetIdx = timeline.AddVector2Track("ui.panelOffset", uiOffsetCurve);
        int tintIdx = timeline.AddVector4Track("shader.tintColor", tintCurve);

        // Add cues out of order to verify sorting.
        timeline.AddCue(1.9f, "NearEnd", tag: 3, payload: 0.9f);
        timeline.AddCue(0.0f, "Start", tag: 1, payload: 0.0f);
        timeline.AddCue(0.15f, "Early", tag: 2, payload: 0.15f);
        timeline.AddCue(2.0f, "End", tag: 4, payload: 1.0f);

        Assert.Equal(2f, timeline.Duration, precision: 5);
        Assert.True(timeline.TryGetFloatTrackIndex("shader.emissiveIntensity", out int resolvedIdx));
        Assert.Equal(emissiveIdx, resolvedIdx);

        var player = new TimelinePlayer(timeline);
        var fired = new List<string>();
        Action<AnimationCue> recordCue = cue => fired.Add(cue.Name);

        // 1. Forward playback in Clamp mode fires each cue exactly once in chronological order.
        player.Advance(0.5f, recordCue);
        Assert.Equal(["Start", "Early"], fired);
        Assert.Equal(1f, player.SampleFloat(emissiveIdx), precision: 4);
        Assert.True(player.SampleVector2(uiOffsetIdx).NearlyEquals(new Vector2(50f, 25f), 1e-3f));
        Assert.True(player.TrySampleVector4("shader.tintColor", out Vector4 sampledTint));
        Assert.Equal(sampledTint, player.SampleVector4(tintIdx));

        player.Advance(1.5f, recordCue);
        Assert.Equal(["Start", "Early", "NearEnd", "End"], fired);
        Assert.True(player.IsFinished);
        Assert.Equal(2f, player.CurrentTime, precision: 5);

        // Further advances after Clamp completion do not re-fire End cue.
        player.Advance(0.5f, recordCue);
        Assert.Equal(4, fired.Count);

        // 2. Looping wrap-around: seek near end (1.8s) and step 0.4s across 2.0s -> 0.2s.
        timeline.WrapMode = CurveWrapMode.Loop;
        fired.Clear();
        player.Reset();
        player.Seek(1.8f);
        player.Advance(0.4f, recordCue);

        Assert.Equal(["NearEnd", "End", "Start", "Early"], fired);
        Assert.Equal(0.2f, player.CurrentTime, precision: 4);
        Assert.False(player.IsFinished);

        // Next small step does not double-fire Start or Early.
        fired.Clear();
        player.Advance(0.1f, recordCue);
        Assert.Empty(fired);
    }

    [Fact]
    public void HumanoidPresets_UnrealMixamoAndUnityRetargetThroughVrmaRetargeter()
    {
        AibouSkeleton unrealRig = CreateUnrealMannequinRig(scale: 1.8f);
        AibouSkeleton mixamoRig = CreateMixamoRig(scale: 1.6f, includePrefix: true);
        AibouSkeleton mixamoNoPrefixRig = CreateMixamoRig(scale: 1.6f, includePrefix: false);
        AibouSkeleton unityRig = CreateUnityHumanoidRig(scale: 2.0f, shoulderBindRollRadians: 20f * Mathf.Deg2Rad);

        HumanoidAvatarMap unrealMap = HumanoidAvatarMap.FromUnrealMannequin(unrealRig);
        HumanoidAvatarMap mixamoMap = HumanoidAvatarMap.FromMixamo(mixamoRig);
        HumanoidAvatarMap mixamoNoPrefixMap = HumanoidAvatarMap.FromMixamo(mixamoNoPrefixRig);
        HumanoidAvatarMap unityMap = HumanoidAvatarMap.FromUnityHumanoid(unityRig);

        // Verify all 22 canonical humanoid bones resolved on every preset.
        for (int b = 0; b < HumanoidAvatarMap.BoneCount; b++)
        {
            var bone = (HumanoidBone)b;
            Assert.True(unrealMap.GetJointIndex(bone) >= 0, $"Unreal preset missed {bone}");
            Assert.True(mixamoMap.GetJointIndex(bone) >= 0, $"Mixamo preset missed {bone}");
            Assert.True(mixamoNoPrefixMap.GetJointIndex(bone) >= 0, $"Mixamo (no prefix) preset missed {bone}");
            Assert.True(unityMap.GetJointIndex(bone) >= 0, $"Unity preset missed {bone}");
        }

        // Retarget Unreal -> Mixamo -> Unity and confirm arm world direction + hips scale invariance.
        var ueToMixamo = new VrmaRetargeter(unrealMap, mixamoMap);
        var mixamoToUnity = new VrmaRetargeter(mixamoMap, unityMap);

        var uePose = new SkeletonPose(unrealRig);
        var mixamoPose = new SkeletonPose(mixamoRig);
        var unityPose = new SkeletonPose(unityRig);

        int ueHips = unrealMap.GetJointIndex(HumanoidBone.Hips);
        int ueArm = unrealMap.GetJointIndex(HumanoidBone.LeftUpperArm);
        uePose.LocalPositions[ueHips] = unrealMap.BindHipsPosition + new Vector3(0f, 0.18f, -0.36f);
        uePose.LocalRotations[ueArm] = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -50f * Mathf.Deg2Rad);

        ueToMixamo.Retarget(uePose, mixamoPose);
        mixamoToUnity.Retarget(mixamoPose, unityPose);

        // Hips translation should scale by (unityScale / unrealScale) = 2.0 / 1.8.
        int unityHips = unityMap.GetJointIndex(HumanoidBone.Hips);
        Vector3 actualUnityDelta = unityPose.LocalPositions[unityHips] - unityMap.BindHipsPosition;
        Vector3 expectedUnityDelta = new Vector3(0f, 0.18f, -0.36f) * (2.0f / 1.8f);
        Assert.True(actualUnityDelta.NearlyEquals(expectedUnityDelta, 1e-3f));

        // Left upper-arm world direction should match between Unreal source and Unity target despite bind roll.
        Span<Vector3> ueGlobalPos = stackalloc Vector3[unrealRig.Joints.Length];
        Span<Quaternion> ueGlobalRot = stackalloc Quaternion[unrealRig.Joints.Length];
        uePose.ComputeGlobalPose(unrealRig, ueGlobalPos, ueGlobalRot);

        Span<Vector3> unityGlobalPos = stackalloc Vector3[unityRig.Joints.Length];
        Span<Quaternion> unityGlobalRot = stackalloc Quaternion[unityRig.Joints.Length];
        unityPose.ComputeGlobalPose(unityRig, unityGlobalPos, unityGlobalRot);

        Vector3 ueDir = (ueGlobalPos[unrealMap.GetJointIndex(HumanoidBone.LeftLowerArm)] - ueGlobalPos[ueArm]).NormalizeSafe();
        Vector3 unityDir = (unityGlobalPos[unityMap.GetJointIndex(HumanoidBone.LeftLowerArm)] - unityGlobalPos[unityMap.GetJointIndex(HumanoidBone.LeftUpperArm)]).NormalizeSafe();
        Assert.True(ueDir.AngleRadians(unityDir) < 1e-3f, $"Expected matching arm directions, angle={ueDir.AngleRadians(unityDir)}");
    }

    [Fact]
    public void TimelinePlayerAndCurves_ZeroSteadyStateAllocations()
    {
        var timeline = new AnimationTimeline { WrapMode = CurveWrapMode.Loop };
        int floatIdx = timeline.AddFloatTrack(
            "shader.dissolve",
            new FloatCurve(
                [
                    new Keyframe<float>(0f, 0f, 0f, 1f, CurveInterpolationMode.CubicHermite),
                    new Keyframe<float>(0.5f, 1f, 0f, -1f, CurveInterpolationMode.CubicHermite),
                    new Keyframe<float>(1f, 0f, -1f, 0f, CurveInterpolationMode.CubicHermite),
                ]));
        int v2Idx = timeline.AddVector2Track(
            "ui.pos",
            new Vector2Curve([new Keyframe<Vector2>(0f, Vector2.Zero), new Keyframe<Vector2>(1f, new Vector2(10f, 20f))]));
        int v3Idx = timeline.AddVector3Track(
            "rig.offset",
            new Vector3Curve([new Keyframe<Vector3>(0f, Vector3.Zero), new Keyframe<Vector3>(1f, Vector3.UnitY)]));
        int v4Idx = timeline.AddVector4Track(
            "shader.color",
            new Vector4Curve([new Keyframe<Vector4>(0f, Vector4.Zero), new Keyframe<Vector4>(1f, Vector4.One)]));
        int qIdx = timeline.AddQuaternionTrack(
            "rig.rot",
            new QuaternionCurve(
                [
                    new Keyframe<Quaternion>(0f, Quaternion.Identity),
                    new Keyframe<Quaternion>(1f, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f)),
                ]));

        timeline.AddCue(0.0f, "LoopStart", tag: 1);
        timeline.AddCue(0.5f, "MidBeat", tag: 2);
        timeline.AddCue(0.95f, "LoopEnd", tag: 3);

        var player = new TimelinePlayer(timeline);
        int cueCounter = 0;
        float sink = 0f;
        Action<AnimationCue> onCue = cue => cueCounter += cue.Tag;

        AllocationGate.AssertZeroAllocation(() =>
        {
            player.Advance(1f / 60f, onCue);
            sink += player.SampleFloat(floatIdx);
            sink += player.SampleVector2(v2Idx).X;
            sink += player.SampleVector3(v3Idx).Y;
            sink += player.SampleVector4(v4Idx).W;
            sink += player.SampleQuaternion(qIdx).W;
        });

        Assert.True(cueCounter > 0);
        Assert.True(float.IsFinite(sink));
    }

    private static AibouSkeleton CreateUnrealMannequinRig(float scale) => CreateRigWithNames(
        scale,
        shoulderBindRollRadians: 0f,
        [
            "pelvis", "spine_01", "spine_02", "spine_03", "neck_01", "head",
            "clavicle_l", "upperarm_l", "lowerarm_l", "hand_l",
            "clavicle_r", "upperarm_r", "lowerarm_r", "hand_r",
            "thigh_l", "calf_l", "foot_l", "ball_l",
            "thigh_r", "calf_r", "foot_r", "ball_r",
        ]);

    private static AibouSkeleton CreateMixamoRig(float scale, bool includePrefix)
    {
        string p = includePrefix ? "mixamorig:" : string.Empty;
        return CreateRigWithNames(
            scale,
            shoulderBindRollRadians: 0f,
            [
                $"{p}Hips", $"{p}Spine", $"{p}Spine1", $"{p}Spine2", $"{p}Neck", $"{p}Head",
                $"{p}LeftShoulder", $"{p}LeftArm", $"{p}LeftForeArm", $"{p}LeftHand",
                $"{p}RightShoulder", $"{p}RightArm", $"{p}RightForeArm", $"{p}RightHand",
                $"{p}LeftUpLeg", $"{p}LeftLeg", $"{p}LeftFoot", $"{p}LeftToeBase",
                $"{p}RightUpLeg", $"{p}RightLeg", $"{p}RightFoot", $"{p}RightToeBase",
            ]);
    }

    private static AibouSkeleton CreateUnityHumanoidRig(float scale, float shoulderBindRollRadians) => CreateRigWithNames(
        scale,
        shoulderBindRollRadians,
        [
            "Hips", "Spine", "Chest", "Upper_Chest", "Neck", "Head",
            "Left_Shoulder", "Left_UpperArm", "Left_LowerArm", "Left_Hand",
            "Right_Shoulder", "Right_UpperArm", "Right_LowerArm", "Right_Hand",
            "Left_UpperLeg", "Left_LowerLeg", "Left_Foot", "Left_Toes",
            "Right_UpperLeg", "Right_LowerLeg", "Right_Foot", "Right_Toes",
        ]);

    private static AibouSkeleton CreateRigWithNames(float scale, float shoulderBindRollRadians, string[] names)
    {
        Quaternion leftShoulderRot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, shoulderBindRollRadians);
        return new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint { Name = names[0], ParentIndex = -1, RestLocalTransform = new Transform(new Vector3(0f, 0.5f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[1], ParentIndex = 0, RestLocalTransform = new Transform(new Vector3(0f, 0.1f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[2], ParentIndex = 1, RestLocalTransform = new Transform(new Vector3(0f, 0.1f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[3], ParentIndex = 2, RestLocalTransform = new Transform(new Vector3(0f, 0.1f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[4], ParentIndex = 3, RestLocalTransform = new Transform(new Vector3(0f, 0.08f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[5], ParentIndex = 4, RestLocalTransform = new Transform(new Vector3(0f, 0.08f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[6], ParentIndex = 3, RestLocalTransform = new Transform(new Vector3(0.08f * scale, 0.05f * scale, 0f), leftShoulderRot, Vector3.One) },
                new SkeletonJoint { Name = names[7], ParentIndex = 6, RestLocalTransform = new Transform(new Vector3(0.1f * scale, 0f, 0f), Quaternion.Conjugate(leftShoulderRot), Vector3.One) },
                new SkeletonJoint { Name = names[8], ParentIndex = 7, RestLocalTransform = new Transform(new Vector3(0.25f * scale, 0f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[9], ParentIndex = 8, RestLocalTransform = new Transform(new Vector3(0.22f * scale, 0f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[10], ParentIndex = 3, RestLocalTransform = new Transform(new Vector3(-0.08f * scale, 0.05f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[11], ParentIndex = 10, RestLocalTransform = new Transform(new Vector3(-0.1f * scale, 0f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[12], ParentIndex = 11, RestLocalTransform = new Transform(new Vector3(-0.25f * scale, 0f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[13], ParentIndex = 12, RestLocalTransform = new Transform(new Vector3(-0.22f * scale, 0f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[14], ParentIndex = 0, RestLocalTransform = new Transform(new Vector3(0.1f * scale, 0f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[15], ParentIndex = 14, RestLocalTransform = new Transform(new Vector3(0f, -0.25f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[16], ParentIndex = 15, RestLocalTransform = new Transform(new Vector3(0f, -0.25f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[17], ParentIndex = 16, RestLocalTransform = new Transform(new Vector3(0f, 0f, 0.08f * scale), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[18], ParentIndex = 0, RestLocalTransform = new Transform(new Vector3(-0.1f * scale, 0f, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[19], ParentIndex = 18, RestLocalTransform = new Transform(new Vector3(0f, -0.25f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[20], ParentIndex = 19, RestLocalTransform = new Transform(new Vector3(0f, -0.25f * scale, 0f), Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = names[21], ParentIndex = 20, RestLocalTransform = new Transform(new Vector3(0f, 0f, 0.08f * scale), Quaternion.Identity, Vector3.One) },
            ],
        };
    }
}
