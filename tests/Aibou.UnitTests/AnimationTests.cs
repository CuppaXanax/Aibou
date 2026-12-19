using System.Numerics;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Content.Serialization;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AnimationTests
{
    [Fact]
    public void MorphStreams_SharePoseHistoryButNotClipOrPrimitiveWeights()
    {
        using var host = AibouHostBuilder.Create().AddContentSystem().AddAnimationSystem(maxInstances: 4).Build();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var animation = host.Services.GetRequiredService<IAnimationSystem>();
        var skeleton = content.RegisterSkeleton(new AibouSkeleton { Joints = [new SkeletonJoint()] });
        var pose = animation.CreateInstance(skeleton, 71);
        var clip = content.RegisterAnimationClip(new AibouAnimationClip
        {
            DurationSeconds = 1f,
            MorphChannels = [new() { MorphTargetIndex = 70, Times = [0f], Weights = [0.25f] }]
        });
        animation.PlayClip(pose, clip);
        var face = animation.CreateMorphStream(pose, 71);
        var teeth = animation.CreateMorphStream(pose, 72);
        animation.SetMorphWeightOverride(face, 70, 0.75f);
        animation.SetJointLocalOverride(pose, 0, new Transform(Vector3.UnitX, Quaternion.Identity, Vector3.One));
        host.RunFrames(1);
        animation.ClearMorphOverrides(face);
        animation.SetMorphWeightOverride(teeth, 70, 0.5f);
        animation.ClearJointLocalOverrides(pose);
        host.RunFrames(1);

        Assert.True(animation.TryGetDeformation(pose, out var body));
        Assert.True(animation.TryGetDeformation(face, out var a));
        Assert.True(animation.TryGetDeformation(teeth, out var b));
        Assert.Equal(0.25f, body.CurrentMorphWeights[70]);
        Assert.Equal(0f, a.CurrentMorphWeights[70]);
        Assert.Equal(0.75f, a.PreviousMorphWeights[70]);
        Assert.Equal(0.5f, b.CurrentMorphWeights[70]);
        Assert.Equal(0f, b.PreviousMorphWeights[70]);
        Assert.Equal(pose, a.SharedPose);
        Assert.Equal(1f, a.PreviousBoneMatrices[0].M41);
        Assert.Equal(0f, b.CurrentBoneMatrices[0].M41);

        animation.DestroyInstance(face);
        var reused = animation.CreateMorphStream(pose, 2);
        Assert.True(animation.TryGetDeformation(reused, out var smaller));
        Assert.Equal(2, smaller.CurrentMorphWeights.Length);
        animation.DestroyInstance(pose);
        Assert.False(animation.TryGetDeformation(teeth, out _));
        Assert.False(animation.TryGetDeformation(reused, out _));
        Assert.Equal(0, animation.ActiveInstanceCount);
    }

    [Fact]
    public void DuplicateJoint_FollowsPrimaryRuntimePoseAndSurvivesBinaryRoundTrip()
    {
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint { Name = "Primary" },
                new SkeletonJoint
                {
                    Name = "Duplicate", PrimaryJointIndex = 0,
                    InverseBindMatrix = Matrix4x4.CreateTranslation(0f, 1f, 0f)
                }
            ]
        };
        using var stream = new MemoryStream();
        AibouBinaryCodec.WriteSkeleton(stream, skeleton);
        stream.Position = 0;
        var restored = AibouBinaryCodec.ReadSkeleton(stream);
        Assert.Equal(0, restored.Joints[1].PrimaryJointIndex);
        using var host = AibouHostBuilder.Create().AddContentSystem().AddAnimationSystem().Build();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var animation = host.Services.GetRequiredService<IAnimationSystem>();
        var handle = animation.CreateInstance(content.RegisterSkeleton(restored));
        animation.SetJointLocalOverride(handle, 0,
            new Transform(new Vector3(2f, 0f, 0f), Quaternion.Identity, Vector3.One));
        host.RunFrames(1);
        Assert.True(animation.TryGetDeformation(handle, out var pose));
        Assert.Equal(2f, pose.CurrentBoneMatrices[0].M41);
        Assert.Equal(2f, pose.CurrentBoneMatrices[1].M41);
        Assert.Equal(1f, pose.CurrentBoneMatrices[1].M42);
    }

    [Fact]
    public async Task AnimationSubsystem_EvaluatesDoubleBufferedPosesBlendingAndZeroAllocTick()
    {
        var profiler = new FrameProfiler(128);
        using var host = AibouHostBuilder.Create()
            .AddContentSystem()
            .AddContentProvider(_ => new VrmMemoryProvider())
            .AddAnimationSystem()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<IContentManager>();
        var anim = host.Services.GetRequiredService<IAnimationSystem>();

        var modelHandle = await content.LoadModelAsync("mem://avatar.vrm");
        Assert.True(content.TryGetModel(modelHandle, out var model) && model is not null);

        var handle = anim.CreateInstance(model!.Skeleton, morphTargetCount: 3);
        anim.PlayClip(handle, model.Animations[0], loop: true);
        anim.SetMorphWeightOverride(handle, 0, 0.85f);

        host.RunFrames(25, 1.0 / 60.0);
        Assert.True(anim.TryGetDeformation(handle, out var data));
        Assert.Equal(4, data.CurrentBoneMatrices.Length);
        Assert.Equal(4, data.PreviousBoneMatrices.Length);
        Assert.Equal(0.85f, data.CurrentMorphWeights[0], precision: 3);

        // Trigger cross-fade blend onto same clip and verify zero steady-state allocations
        anim.PlayClip(handle, model.Animations[0], loop: true, blendDurationSeconds: 0.25f);
        profiler.Reset();
        host.RunFrames(30, 1.0 / 60.0);

        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);

        anim.ClearMorphOverrides(handle);
        anim.DestroyInstance(handle);
        Assert.Equal(0, anim.ActiveInstanceCount);
        Assert.False(anim.TryGetDeformation(handle, out _));
    }

    private sealed class VrmMemoryProvider : IContentProvider
    {
        public string Name => "VrmMem";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream(SampleAssetGenerator.GenerateVrm1HumanoidAvatar(), writable: false));
    }
}
