using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;

namespace Aibou.Animation;

internal sealed class AnimationInstanceState
{
    public const int MaxBones = 512;
    public const int MaxMorphs = 16;

    public bool Active;
    public AibouSkeleton Skeleton = null!;
    public AibouAnimationClip? CurrentClip;
    public AibouAnimationClip? BlendFromClip;
    public float CurrentTime;
    public float BlendFromTime;
    public float BlendElapsed;
    public float BlendDuration;
    public bool Loop = true;
    public bool SkeletonDirty = true;
    public bool MorphDirty = true;
    public bool PreviousPoseNeedsSync;
    public float BaseBoundRadius = 1.0f;
    public ulong PoseVersion;

    public readonly Transform[] LocalTransforms = new Transform[MaxBones];
    public readonly Transform[] BlendLocalTransforms = new Transform[MaxBones];
    public readonly Transform[] JointOverrides = new Transform[MaxBones];
    public readonly bool[] HasJointOverride = new bool[MaxBones];
    public readonly Matrix4x4[] WorldMatrices = new Matrix4x4[MaxBones];
    public readonly Matrix4x4[] CurrentSkinMatrices = new Matrix4x4[MaxBones];
    public readonly Matrix4x4[] PreviousSkinMatrices = new Matrix4x4[MaxBones];

    public readonly float[] CurrentMorphWeights = new float[MaxMorphs];
    public readonly float[] PreviousMorphWeights = new float[MaxMorphs];
    public readonly float[] MorphOverrides = new float[MaxMorphs];
    public readonly bool[] HasMorphOverride = new bool[MaxMorphs];
    public int MorphCount;
    public int BoneCount;

    public void InitializeIdentity(AibouSkeleton skeleton, int morphCount, float boundRadius)
    {
        Active = true;
        Skeleton = skeleton;
        if (skeleton.Joints.Length > MaxBones)
        {
            throw new ArgumentException($"A skeleton cannot exceed {MaxBones} joints.", nameof(skeleton));
        }

        BoneCount = skeleton.Joints.Length;
        MorphCount = System.Math.Min(morphCount, MaxMorphs);
        BaseBoundRadius = boundRadius;
        CurrentClip = null;
        BlendFromClip = null;
        CurrentTime = 0;
        PoseVersion = 1;

        for (int i = 0; i < BoneCount; i++)
        {
            LocalTransforms[i] = skeleton.Joints[i].RestLocalTransform;
            WorldMatrices[i] = Matrix4x4.Identity;
            CurrentSkinMatrices[i] = Matrix4x4.Identity;
            PreviousSkinMatrices[i] = Matrix4x4.Identity;
        }
        Array.Clear(CurrentMorphWeights);
        Array.Clear(PreviousMorphWeights);
        Array.Clear(MorphOverrides);
        Array.Clear(HasMorphOverride);
        Array.Clear(HasJointOverride);
    }
}
