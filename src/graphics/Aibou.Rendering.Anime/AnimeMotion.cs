using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.Humanoid;
using Aibou.Animation.Spring;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Anime;

/// <summary>Samples the canonical joints independently of palette order, then integrates secondary motion.</summary>
public sealed class AnimeMotion
{
    private readonly AibouSkeleton skeleton;
    private readonly HumanoidAvatarMap map;
    private readonly SpringBoneSolver springs;

    /// <summary>Allocate once per animated character.</summary>
    public AnimeMotion(AnimeCharacter character)
    {
        skeleton = character.Skeleton;
        map = HumanoidAvatarMap.BuildFromSkeleton(skeleton);
        springs = new(character.Springs);
        Pose = new(skeleton);
    }

    /// <summary>The reusable local pose after sampling.</summary>
    public SkeletonPose Pose { get; }

    /// <summary>Reset spring history at discontinuities.</summary>
    public void Reset() => springs.Reset();

    /// <summary>Phase is in cycles, independent of the time step. Wind is a world-space acceleration.</summary>
    public void Sample(AnimePose mode, float phase, Quaternion head, float seconds, Matrix4x4 world, Vector3 wind)
    {
        Pose.ResetToBindPose(skeleton);
        float a = MathF.Tau * phase;
        float breath = MathF.Sin(a);
        float stride = mode == AnimePose.Walk ? MathF.Cos(a) : 0;
        void Turn(HumanoidBone bone, float pitch, float yaw = 0, float roll = 0)
        {
            if (map.TryGetJointIndex(bone, out int i))
            {
                Pose.LocalRotations[i] *= Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll);
            }
        }
        if (map.TryGetJointIndex(HumanoidBone.Hips, out int root))
        {
            float height = map.HipsHeight;
            Pose.LocalPositions[root] += height * new Vector3(.012f * breath,
                mode == AnimePose.Walk ? -.008f - .022f * stride * stride : .002f * breath, 0);
        }
        Turn(HumanoidBone.UpperChest, -.013f * breath, .065f * stride);
        Turn(HumanoidBone.Neck, .013f * breath, -.065f * stride);
        Pose.LocalRotations[skeleton.HeadBoneIndex] = head;
        for (int s = -1; s <= 1; s += 2)
        {
            bool left = s > 0;
            float swing = mode == AnimePose.Walk ? MathF.Max(0, -s * breath) : 0;
            float bend = .14f * Math.Abs(stride) + .76f * swing * swing;
            float step = -.21f * s * stride;
            Turn(left ? HumanoidBone.LeftUpperLeg : HumanoidBone.RightUpperLeg, step - bend / 2);
            Turn(left ? HumanoidBone.LeftLowerLeg : HumanoidBone.RightLowerLeg, bend);
            Turn(left ? HumanoidBone.LeftFoot : HumanoidBone.RightFoot, -step - bend / 2 + .12f * swing);
            float pitch = .21f * s * stride;
            float elbow = -.14f * Math.Abs(stride);
            float roll = mode == AnimePose.Walk ? .09f : .015f * breath;
            if (mode == AnimePose.Wave && left)
            {
                pitch = -.61f;
                roll = 1.21f;
                elbow = -1.76f;
                Turn(HumanoidBone.LeftHand, 0, 0, .32f * breath);
            }
            else if (mode == AnimePose.Reach && !left)
            {
                pitch = -1.12f;
                elbow = -.37f;
            }
            else if (mode == AnimePose.Spread)
            {
                roll = 1.02f;
            }
            Turn(left ? HumanoidBone.LeftUpperArm : HumanoidBone.RightUpperArm, pitch, 0, roll * s);
            Turn(left ? HumanoidBone.LeftLowerArm : HumanoidBone.RightLowerArm, elbow);
        }
        springs.Step(seconds, [], wind, Pose, skeleton, world);
    }
}
