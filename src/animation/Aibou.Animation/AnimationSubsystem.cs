using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Math;

namespace Aibou.Animation;

/// <summary>
/// Evaluates skeletal hierarchies, keyframe interpolation, cross-fade pose blending, and morph-target weights each frame without steady-state managed allocations.
/// </summary>
public sealed class AnimationSubsystem : IAnimationSystem, IEngineSubsystem
{
    /// <summary>Default maximum number of concurrent animated instances.</summary>
    public const int DefaultMaxInstances = 2048;

    private readonly IContentManager _content;
    private readonly AnimationInstanceState[] _instances;
    private readonly int[] _activeEvalIndices;
    private readonly JobRangeDelegate _evaluateRange;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2213:Disposable fields should be disposed", Justification = "Borrowed from IAibouServiceProvider; the host owns JobScheduler lifetime.")]
    private JobScheduler? _jobScheduler;
    private int _activeCount;
    private int _activeEvalCount;
    private float _tickDeltaTime;

    /// <inheritdoc />
    public string Name => "Aibou.Animation";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => -10; // Runs before rendering
    /// <summary>Gets the active instance count.</summary>
    public int ActiveInstanceCount => _activeCount;
    /// <summary>Gets the maximum number of concurrent animated instances supported by this pool.</summary>
    public int MaxInstanceCapacity => _instances.Length;
    /// <summary>Gets or sets the timing policy used by animation evaluation.</summary>
    public AnimationUpdatePolicy UpdatePolicy { get; set; } = AnimationUpdatePolicy.Simulation;
    /// <summary>Gets the delta supplied to the most recent evaluation.</summary>
    public float LastDeltaTime => _tickDeltaTime;

    /// <summary>Initializes a new instance of <see cref="AnimationSubsystem"/> with <see cref="DefaultMaxInstances"/> capacity.</summary>
    public AnimationSubsystem(IContentManager content)
        : this(content, DefaultMaxInstances)
    {
    }

    /// <summary>Initializes a new instance of <see cref="AnimationSubsystem"/> with an explicit instance pool capacity.</summary>
    public AnimationSubsystem(IContentManager content, int maxInstances)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxInstances, 2);
        _content = content;
        _instances = new AnimationInstanceState[maxInstances];
        _activeEvalIndices = new int[maxInstances];
        _evaluateRange = EvaluateActiveRange;
        for (int i = 0; i < _instances.Length; i++)
        {
            _instances[i] = new AnimationInstanceState();
        }
    }

    /// <summary>Initializes this subsystem with the host services before its first tick.</summary>
    public void Initialize(IAibouServiceProvider services) => _jobScheduler = services.GetService<JobScheduler>();
    /// <summary>Releases subsystem resources after the host stops ticking it.</summary>
    public void Shutdown() { }

    /// <summary>Creates instance.</summary>
    public DeformationHandle CreateInstance(AssetHandle<AibouSkeleton> skeletonHandle, int morphTargetCount = 0, float baseBoundRadius = 1.0f)
    {
        if (!_content.TryGetSkeleton(skeletonHandle, out var skeleton) || skeleton is null)
        {
            throw new InvalidOperationException($"Skeleton handle {skeletonHandle} not found.");
        }

        return AllocateInstance(skeleton, morphTargetCount, baseBoundRadius, default);
    }

    /// <inheritdoc />
    public DeformationHandle CreateMorphStream(DeformationHandle pose, int morphTargetCount)
    {
        if (!pose.IsValid || pose.Value >= _instances.Length || !_instances[pose.Value].Active ||
            _instances[pose.Value].SharedPose.IsValid)
        {
            throw new ArgumentException("A morph stream requires a live pose instance.", nameof(pose));
        }

        var parent = _instances[pose.Value];
        return AllocateInstance(parent.Skeleton, morphTargetCount, parent.BaseBoundRadius, pose);
    }

    private DeformationHandle AllocateInstance(AibouSkeleton skeleton, int morphTargetCount, float baseBoundRadius, DeformationHandle pose)
    {
        for (int i = 1; i < _instances.Length; i++)
        {
            if (!_instances[i].Active)
            {
                _instances[i].InitializeIdentity(skeleton, morphTargetCount, baseBoundRadius, pose);
                EvaluateSkinning(_instances[i], copyToPrevious: true);
                _activeCount++;
                return new DeformationHandle((uint)i);
            }
        }
        throw new InvalidOperationException("Animation instance pool exhausted.");
    }

    /// <summary>Destroys instance.</summary>
    public void DestroyInstance(DeformationHandle handle)
    {
        if (!handle.IsValid || handle.Value >= _instances.Length)
        {
            return;
        }

        if (_instances[handle.Value].Active)
        {
            _instances[handle.Value].Active = false;
            _activeCount--;
            if (!_instances[handle.Value].SharedPose.IsValid)
            {
                foreach (var stream in _instances)
                {
                    if (stream.Active && stream.SharedPose == handle)
                    {
                        stream.Active = false;
                        _activeCount--;
                    }
                }
            }
        }
    }

    /// <summary>Starts the specified animation clip on the target entity.</summary>
    public void PlayClip(DeformationHandle handle, AssetHandle<AibouAnimationClip> clipHandle, bool loop = true, float blendDurationSeconds = 0.0f)
    {
        if (!handle.IsValid || handle.Value >= _instances.Length)
        {
            return;
        }

        var inst = _instances[handle.Value];
        if (!inst.Active || inst.SharedPose.IsValid)
        {
            return;
        }

        if (!_content.TryGetAnimationClip(clipHandle, out var clip) || clip is null)
        {
            return;
        }

        bool previousClipHadJointChannels = inst.CurrentClip is not null &&
            inst.CurrentClip.JointChannels.Length > 0;

        if (blendDurationSeconds > 0f && inst.CurrentClip is not null)
        {
            inst.BlendFromClip = inst.CurrentClip;
            inst.BlendFromTime = inst.CurrentTime;
            inst.BlendElapsed = 0f;
            inst.BlendDuration = blendDurationSeconds;
        }
        else
        {
            inst.BlendFromClip = null;
            inst.BlendDuration = 0f;
        }

        inst.CurrentClip = clip;
        inst.CurrentTime = 0f;
        inst.Loop = loop;
        if (previousClipHadJointChannels || clip.JointChannels.Length > 0)
        {
            inst.SkeletonDirty = true;
        }

        inst.MorphDirty = true;
    }

    /// <summary>Sets the morph weight override.</summary>
    public void SetMorphWeightOverride(DeformationHandle handle, int morphIndex, float weight)
    {
        if (!handle.IsValid || handle.Value >= _instances.Length)
        {
            return;
        }

        var inst = _instances[handle.Value];
        if (!inst.Active || morphIndex < 0 || morphIndex >= inst.MorphCount)
        {
            return;
        }

        inst.MorphOverrides[morphIndex] = System.Math.Clamp(weight, 0f, 1f);
        inst.HasMorphOverride[morphIndex] = true;
        inst.MorphDirty = true;
    }

    /// <summary>Clears morph overrides.</summary>
    public void ClearMorphOverrides(DeformationHandle handle)
    {
        if (!handle.IsValid || handle.Value >= _instances.Length)
        {
            return;
        }

        var inst = _instances[handle.Value];
        if (!inst.Active)
        {
            return;
        }

        Array.Clear(inst.HasMorphOverride);
        inst.MorphDirty = true;
    }

    /// <inheritdoc />
    public void SetJointLocalOverride(DeformationHandle handle, int jointIndex, Transform local)
    {
        if (!handle.IsValid || handle.Value >= _instances.Length)
        {
            return;
        }

        var inst = _instances[handle.Value];
        if (!inst.Active || (uint)jointIndex >= (uint)inst.BoneCount)
        {
            return;
        }

        inst.JointOverrides[jointIndex] = local;
        inst.HasJointOverride[jointIndex] = true;
        inst.SkeletonDirty = true;
    }

    /// <inheritdoc />
    public void ClearJointLocalOverrides(DeformationHandle handle)
    {
        if (!handle.IsValid || handle.Value >= _instances.Length)
        {
            return;
        }

        var inst = _instances[handle.Value];
        if (inst.Active && !inst.SharedPose.IsValid)
        {
            Array.Clear(inst.HasJointOverride);
            inst.SkeletonDirty = true;
        }
    }

    /// <summary>Advances this subsystem for the current frame.</summary>
    public void Tick(FrameContext context)
    {
        _tickDeltaTime = UpdatePolicy switch
        {
            AnimationUpdatePolicy.Simulation => context.AnimationDeltaTimeSeconds,
            AnimationUpdatePolicy.Unscaled => context.RenderDeltaTimeSeconds,
            AnimationUpdatePolicy.Manual => 0f,
            _ => throw new InvalidOperationException("Unknown animation update policy.")
        };
        _activeEvalCount = 0;
        int skeletalCount = 0;
        for (int i = 1; i < _instances.Length; i++)
        {
            var inst = _instances[i];
            if (!inst.Active)
            {
                continue;
            }

            _activeEvalIndices[_activeEvalCount++] = i;
            if (inst.SkeletonDirty ||
                (inst.CurrentClip is not null && inst.CurrentClip.JointChannels.Length > 0) ||
                (inst.BlendFromClip is not null && inst.BlendFromClip.JointChannels.Length > 0))
            {
                skeletalCount++;
            }
        }

        if (skeletalCount >= 32 && !OperatingSystem.IsBrowser() && _jobScheduler is not null)
        {
            _jobScheduler.DispatchParallelFor(_activeEvalCount, batchSize: 1, _evaluateRange, adaptiveInlineThreshold: 1);
        }
        else
        {
            EvaluateActiveRange(0, _activeEvalCount, 0);
        }
    }

    private void EvaluateActiveRange(int start, int end, int workerIndex)
    {
        _ = workerIndex;
        for (int item = start; item < end; item++)
        {
            EvaluateInstance(_instances[_activeEvalIndices[item]], _tickDeltaTime);
        }
    }

    private static void EvaluateInstance(AnimationInstanceState inst, float dt)
    {
        bool hasClip = inst.CurrentClip is not null;
        bool evaluateSkeleton = inst.SkeletonDirty ||
            (hasClip && inst.CurrentClip!.JointChannels.Length > 0) ||
            (inst.BlendFromClip is not null && inst.BlendFromClip.JointChannels.Length > 0);
        bool updateMorphs = hasClip || inst.MorphDirty;

        if (evaluateSkeleton)
        {
            Array.Copy(inst.CurrentSkinMatrices, inst.PreviousSkinMatrices, inst.BoneCount);
        }
        else if (inst.PreviousPoseNeedsSync)
        {
            Array.Copy(inst.CurrentSkinMatrices, inst.PreviousSkinMatrices, inst.BoneCount);
            inst.PreviousPoseNeedsSync = false;
        }

        if (inst.MorphCount > 0)
        {
            Array.Copy(inst.CurrentMorphWeights, inst.PreviousMorphWeights, inst.MorphCount);
        }

        if (evaluateSkeleton)
        {
            for (int b = 0; b < inst.BoneCount; b++)
            {
                inst.LocalTransforms[b] = inst.Skeleton.Joints[b].RestLocalTransform;
            }
        }

        if (updateMorphs)
        {
            Array.Clear(inst.CurrentMorphWeights, 0, inst.MorphCount);
        }

        if (hasClip)
        {
            inst.CurrentTime += dt;
            if (inst.Loop && inst.CurrentClip!.DurationSeconds > 0f)
            {
                inst.CurrentTime %= inst.CurrentClip.DurationSeconds;
            }
            else
            {
                inst.CurrentTime = System.Math.Min(inst.CurrentTime, inst.CurrentClip!.DurationSeconds);
            }

            SampleClip(inst.CurrentClip!, inst.CurrentTime, inst.LocalTransforms,
                updateMorphs ? inst.CurrentMorphWeights : Span<float>.Empty, inst.BoneCount, inst.MorphCount);

            if (evaluateSkeleton && inst.BlendFromClip is not null && inst.BlendDuration > 0f)
            {
                inst.BlendElapsed += dt;
                float alpha = System.Math.Clamp(inst.BlendElapsed / inst.BlendDuration, 0f, 1f);
                if (alpha >= 1f)
                {
                    inst.BlendFromClip = null;
                }
                else
                {
                    for (int b = 0; b < inst.BoneCount; b++)
                    {
                        inst.BlendLocalTransforms[b] = inst.Skeleton.Joints[b].RestLocalTransform;
                    }

                    inst.BlendFromTime = (inst.BlendFromTime + dt) %
                        System.Math.Max(0.001f, inst.BlendFromClip.DurationSeconds);
                    SampleClip(inst.BlendFromClip, inst.BlendFromTime, inst.BlendLocalTransforms,
                        Span<float>.Empty, inst.BoneCount, 0);

                    for (int b = 0; b < inst.BoneCount; b++)
                    {
                        inst.LocalTransforms[b] = new Transform(
                            Vector3.Lerp(inst.BlendLocalTransforms[b].Position, inst.LocalTransforms[b].Position, alpha),
                            Quaternion.Slerp(inst.BlendLocalTransforms[b].Rotation, inst.LocalTransforms[b].Rotation, alpha),
                            Vector3.Lerp(inst.BlendLocalTransforms[b].Scale, inst.LocalTransforms[b].Scale, alpha));
                    }
                }
            }
        }

        if (updateMorphs)
        {
            for (int m = 0; m < inst.MorphCount; m++)
            {
                if (inst.HasMorphOverride[m])
                {
                    inst.CurrentMorphWeights[m] = inst.MorphOverrides[m];
                }
            }
            inst.MorphDirty = false;
        }

        if (evaluateSkeleton)
        {
            for (int b = 0; b < inst.BoneCount; b++)
            {
                if (inst.HasJointOverride[b])
                {
                    inst.LocalTransforms[b] = inst.JointOverrides[b];
                }
            }

            EvaluateSkinning(inst, copyToPrevious: false);
            inst.SkeletonDirty = false;
            inst.PreviousPoseNeedsSync = true;
        }

        inst.PoseVersion++;
    }

    internal static void SampleClip(
        AibouAnimationClip clip,
        float time,
        Span<Transform> targetLocal,
        Span<float> targetMorphs,
        int boneCount,
        int morphCount)
    {
        for (int c = 0; c < clip.JointChannels.Length; c++)
        {
            var ch = clip.JointChannels[c];
            if (ch.JointIndex < 0 || ch.JointIndex >= boneCount || ch.Times.Length == 0)
            {
                continue;
            }

            FindKeyframes(ch.Times, time, out int k0, out int k1, out float t);
            ref Transform tr = ref targetLocal[ch.JointIndex];

            if (ch.Translations is not null && ch.Translations.Length > k1)
            {
                tr.Position = Vector3.Lerp(ch.Translations[k0], ch.Translations[k1], t);
            }

            if (ch.Rotations is not null && ch.Rotations.Length > k1)
            {
                tr.Rotation = Quaternion.Slerp(ch.Rotations[k0], ch.Rotations[k1], t);
            }

            if (ch.Scales is not null && ch.Scales.Length > k1)
            {
                tr.Scale = Vector3.Lerp(ch.Scales[k0], ch.Scales[k1], t);
            }
        }

        if (!targetMorphs.IsEmpty)
        {
            for (int c = 0; c < clip.MorphChannels.Length; c++)
            {
                var ch = clip.MorphChannels[c];
                if (ch.MorphTargetIndex < 0 || ch.MorphTargetIndex >= morphCount || ch.Times.Length == 0)
                {
                    continue;
                }

                FindKeyframes(ch.Times, time, out int k0, out int k1, out float t);
                targetMorphs[ch.MorphTargetIndex] = ch.Weights[k0] + (ch.Weights[k1] - ch.Weights[k0]) * t;
            }
        }
    }

    private static void FindKeyframes(float[] times, float time, out int k0, out int k1, out float t)
    {
        if (times.Length == 1 || time <= times[0])
        {
            k0 = k1 = 0;
            t = 0f;
            return;
        }
        if (time >= times[^1])
        {
            k0 = k1 = times.Length - 1;
            t = 0f;
            return;
        }

        int low = 0;
        int high = times.Length - 1;
        while (low < high - 1)
        {
            int mid = low + ((high - low) >> 1);
            if (time < times[mid])
            {
                high = mid;
            }
            else
            {
                low = mid;
            }
        }
        k0 = low;
        k1 = high;
        float span = times[k1] - times[k0];
        t = span > 1e-6f ? (time - times[k0]) / span : 0f;
    }

    private static void EvaluateSkinning(AnimationInstanceState inst, bool copyToPrevious)
    {
        for (int i = 0; i < inst.BoneCount; i++)
        {
            int primary = inst.Skeleton.Joints[i].PrimaryJointIndex;
            if (primary >= 0 && primary < inst.BoneCount)
            {
                inst.LocalTransforms[i] = inst.LocalTransforms[primary];
            }

            Matrix4x4 local = inst.LocalTransforms[i].ToMatrix();
            int parent = inst.Skeleton.Joints[i].ParentIndex;
            Matrix4x4 world = (parent >= 0 && parent < i)
                ? local * inst.WorldMatrices[parent]
                : local;

            inst.WorldMatrices[i] = world;
            inst.CurrentSkinMatrices[i] = inst.Skeleton.Joints[i].InverseBindMatrix * world;
        }

        if (copyToPrevious)
        {
            Array.Copy(inst.CurrentSkinMatrices, inst.PreviousSkinMatrices, inst.BoneCount);
        }
    }

    /// <summary>Attempts to get deformation.</summary>
    public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
    {
        if (!handle.IsValid || handle.Value >= _instances.Length || !_instances[handle.Value].Active)
        {
            data = default;
            return false;
        }

        var inst = _instances[handle.Value];
        var pose = inst.SharedPose.IsValid ? _instances[inst.SharedPose.Value] : inst;
        data = new DeformationFrameData(
            pose.CurrentSkinMatrices.AsSpan(0, pose.BoneCount),
            pose.PreviousSkinMatrices.AsSpan(0, pose.BoneCount),
            inst.CurrentMorphWeights.AsSpan(0, inst.MorphCount),
            inst.PreviousMorphWeights.AsSpan(0, inst.MorphCount),
            new BoundingSphere(Vector3.Zero, inst.BaseBoundRadius * 1.25f),
            inst.PoseVersion, inst.SharedPose);
        return true;
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose() { }
}
