using System.Numerics;
using Aibou.Animation;
using Aibou.Animation.Avatars;
using Aibou.Animation.Blending;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AvatarRuntimeTests
{
    [Fact]
    public void BinaryAndContinuousOverridesRespectGroupsAndClearStaleOutputs()
    {
        var skeleton = new AibouSkeleton { Joints = [new()] };
        var runtime = new AvatarRuntime(new AibouModel
        {
            Primitives = [default, default],
            Avatar = new AvatarDefinition
            {
                Expressions =
                [
                    new() { Name = "blink", OverrideBlink = AvatarOverride.Block, MorphBinds = [new(0, 48, 1f)] },
                    new() { Name = "blinkLeft", IsBinary = true },
                    new() { Name = "aa" },
                    new() { Name = "happy", OverrideBlink = AvatarOverride.Blend,
                        MorphBinds = [new(0, 48, 0.5f), new(1, 48, 1f)] },
                    new() { Name = "sad", OverrideBlink = AvatarOverride.Blend },
                    new() { Name = "silence", IsBinary = true, OverrideMouth = AvatarOverride.Block },
                ],
            },
        }, skeleton);
        var pose = new SkeletonPose(skeleton);
        runtime.SetExpression("blink", 1f);
        runtime.SetExpression("blinkLeft", 1f);
        runtime.SetExpression("aa", 0.8f);
        runtime.SetExpression("silence", 0.5f);
        runtime.SetExpression("happy", 0.25f);
        runtime.SetExpression("sad", 0.25f);
        runtime.Seek(pose);
        Assert.Equal(0.5f, runtime.GetExpression("blink"));
        Assert.Equal(0f, runtime.GetExpression("blinkLeft"));
        Assert.Equal(0.8f, runtime.GetExpression("aa"));
        Assert.Equal(0.625f, runtime.GetMorphWeights(0)[48]);
        Assert.Equal(0.25f, runtime.GetMorphWeights(1)[48]);
        runtime.SetExpression("silence", 0.51f);
        runtime.Seek(pose);
        Assert.Equal(0f, runtime.GetExpression("aa"));
        runtime.ClearExpressions();
        runtime.Seek(pose);
        Assert.Equal(0f, runtime.GetMorphWeights(0)[48]);
    }

    [Fact]
    public void AttachPublishesIndependentStreamsAndBlendsFromSharedMaterialWithoutMutation()
    {
        using var host = AibouHostBuilder.Create().AddContentSystem().AddAnimationSystem(5).Build();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var animation = host.Services.GetRequiredService<IAnimationSystem>();
        var skeleton = new AibouSkeleton { Joints = [new() { Name = "Head" }] };
        var material = new AibouMaterial();
        material.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.5f));
        material.SetVector("textureTransform", new Vector4(2f, 3f, 0.25f, 0.5f));
        var model = new AibouModel
        {
            Skeleton = content.RegisterSkeleton(skeleton),
            Materials = [content.RegisterMaterial(material)],
            Primitives = [default, default],
            Avatar = new AvatarDefinition
            {
                Expressions =
                [
                    new() { Name = "warm", MorphBinds = [new(0, 37, 1f), new(1, 37, 0.25f)],
                        MaterialBinds = [new(0, MaterialParameterNames.BaseColor, Vector4.One)],
                        TextureBinds = [new(0, Vector2.Zero, Vector2.One)] },
                    new() { Name = "cool", MaterialBinds = [new(0, MaterialParameterNames.BaseColor, Vector4.Zero)] },
                ],
            },
        };
        var runtime = new AvatarRuntime(model, skeleton, content);
        runtime.Attach(animation);
        runtime.SetExpression("warm", 0.5f);
        runtime.SetExpression("cool", 0.25f);
        runtime.Seek(new SkeletonPose(skeleton));
        host.RunFrames(1);
        Assert.True(animation.TryGetDeformation(runtime.GetDeformation(0), out var left));
        Assert.True(animation.TryGetDeformation(runtime.GetDeformation(1), out var right));
        Assert.Equal(0.5f, left.CurrentMorphWeights[37]);
        Assert.Equal(0.125f, right.CurrentMorphWeights[37]);
        Assert.True(runtime.TryGetTextureTransform(0, out var uv));
        Assert.Equal(new Vector4(1f, 1.5f, 0.625f, 0.75f), uv);
        Assert.True(runtime.TryGetMaterialVector(0, MaterialParameterNames.BaseColor, out var color));
        Assert.Equal(new Vector4(0.625f), color);
        Assert.Equal(new Vector4(0.5f), material.GetVector(MaterialParameterNames.BaseColor));
        runtime.Detach();
        Assert.Equal(0, animation.ActiveInstanceCount);
    }

    [Fact]
    public void GazeUsesBindAxesWhenTheHeadPrecedesItsParent()
    {
        var skeleton = new AibouSkeleton
        {
            Joints = [new() { Name = "Head", ParentIndex = 1 }, new()
            {
                Name = "Root",
                RestLocalTransform = new Transform(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2), Vector3.One)
            }]
        };
        var runtime = new AvatarRuntime(new AibouModel
        {
            Avatar = new AvatarDefinition
            {
                LookAt = new AvatarLookAt { UseExpressions = true, HorizontalOuter = new(90f, 1f) },
                Expressions = [new() { Name = "lookRight" }]
            }
        }, skeleton)
        { GazeTarget = Vector3.UnitX - Vector3.UnitZ };
        runtime.Seek(new SkeletonPose(skeleton));
        Assert.Equal(0.5f, runtime.GetExpression("lookRight"), precision: 5);
    }

    [Fact]
    public void ReplacementRebindsRoleOffsetsAndGazeUnderTransformedRoot()
    {
        var first = new AibouSkeleton { Joints = [new() { Name = "Head" }] };
        var runtime = new AvatarRuntime(new AibouModel { Avatar = new AvatarDefinition { LookAt = new() } }, first)
        {
            RootWorldTransform = Matrix4x4.CreateTranslation(10f, 0f, 0f),
            GazeTarget = new Vector3(11f, 2f, -1f),
        };
        runtime.SetExpression("smile", 0.5f);
        runtime.SetAttachment("hat", "Head", Matrix4x4.CreateTranslation(Vector3.UnitY));
        runtime.SetRotationOffset("Head", Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4f));
        runtime.Seek(new SkeletonPose(first));
        Assert.True(runtime.TryGetAttachment("hat", out var before));
        var second = new AibouSkeleton
        {
            Joints = [new(), new() { Name = "skull", HumanoidBoneName = "head", ParentIndex = 0,
                RestLocalTransform = new Transform(Vector3.UnitY * 2f, Quaternion.Identity, Vector3.One) }],
        };
        runtime.ReplaceAvatar(new AibouModel
        {
            Avatar = new AvatarDefinition
            {
                LookAt = new AvatarLookAt { UseExpressions = true, HorizontalOuter = new(90f, 1f) },
                Expressions = [new() { Name = "lookRight" }, new() { Name = "smile", OverrideLookAt = AvatarOverride.Blend }],
            },
        }, second);
        runtime.Seek(new SkeletonPose(second));
        Assert.True(runtime.TryGetAttachment("hat", out var after));
        Assert.Equal(before.M11, after.M11, precision: 5);
        Assert.Equal(new Vector3(10f, 3f, 0f), after.Translation);
        Assert.Equal(0.5f, runtime.GetExpression("lookRight"), precision: 5);
    }

    [Fact]
    public void ProceduralPassSeesExpressionAndEyePoseBeforeOrderedRotationRollAndAim()
    {
        var skeleton = new AibouSkeleton
        {
            Joints = [new() { Name = "Head" }, new() { Name = "LeftEye", ParentIndex = 0 }, new(), new(), new(), new()],
        };
        var runtime = new AvatarRuntime(new AibouModel
        {
            Avatar = new AvatarDefinition
            {
                LookAt = new AvatarLookAt { HorizontalInner = new(45f, 30f) },
                Expressions = [new() { Name = "move", BoneBinds = [new(2, Vector3.UnitX, Quaternion.Identity)] }],
                Constraints =
                [
                    new(4, 3, AvatarConstraintKind.Roll, Vector3.UnitY, 0.5f),
                    new(3, 2, AvatarConstraintKind.Rotation, default, 1f),
                    new(5, 2, AvatarConstraintKind.Aim, Vector3.UnitZ, 1f),
                ],
            },
        }, skeleton)
        {
            GazeTarget = Vector3.UnitX - Vector3.UnitZ,
            Procedural = (pose, _) =>
            {
                Assert.Equal(Vector3.UnitX, pose.LocalPositions[2]);
                Assert.Equal(0.5f, Vector3.Transform(-Vector3.UnitZ, pose.LocalRotations[1]).X, precision: 5);
                pose.LocalRotations[2] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
            },
        };
        runtime.SetExpression("move", 1f);
        var input = new SkeletonPose(skeleton);
        runtime.Seek(input);
        Assert.Equal(MathF.Sqrt(0.5f), Vector3.Transform(Vector3.UnitZ, runtime.Pose.LocalRotations[4]).X, precision: 5);
        Assert.Equal(1f, Vector3.Transform(Vector3.UnitZ, runtime.Pose.LocalRotations[5]).X, precision: 5);
        Assert.Equal(Vector3.Zero, input.LocalPositions[2]);
    }

    [Fact]
    public void SpringCenterFollowsTeleportAndOnlyUsesSelectedAnimatedColliders()
    {
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new(),
                new() { ParentIndex = 0 },
                new() { ParentIndex = 1, RestLocalTransform = new Transform(-Vector3.UnitY, Quaternion.Identity, Vector3.One) },
                new() { ParentIndex = 0 },
            ],
        };
        var runtime = new AvatarRuntime(new AibouModel
        {
            Avatar = new AvatarDefinition
            {
                Springs = [new() { CenterJointIndex = 0, ColliderIndices = [1],
                    Joints = [new(1, 0, 0, 0, default, 0), new(2, 0, 0, 0, default, 0)] }],
                Colliders =
                [
                    new(0, new Vector3(-0.1f, -1, 0), new Vector3(-0.1f, -1, 0), 0.5f),
                    new(3, -Vector3.UnitZ, Vector3.UnitZ, 0.3f),
                ],
            },
        }, skeleton);
        var input = new SkeletonPose(skeleton);
        runtime.Evaluate(input, 1f / 60f);
        runtime.RootWorldTransform = Matrix4x4.CreateTranslation(20, 0, 0);
        runtime.Evaluate(input, 1f / 60f);
        Assert.Equal(Quaternion.Identity, runtime.Pose.LocalRotations[1]);
        input.LocalPositions[3] = new Vector3(-0.1f, -1f, 0f);
        runtime.Evaluate(input, 1f / 60f);
        Assert.True(Vector3.Transform(-Vector3.UnitY, runtime.Pose.LocalRotations[1]).X > 0.1f);
    }

    [Fact]
    public void SpringUsesExplicitBranchTipAndReplaysAfterSeekWithoutInheritedVelocity()
    {
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new(),
                new() { ParentIndex = 0, RestLocalTransform = new Transform(Vector3.UnitX, Quaternion.Identity, Vector3.One) },
                new() { ParentIndex = 0, RestLocalTransform = new Transform(-Vector3.UnitY, Quaternion.Identity, Vector3.One) },
            ],
        };
        var runtime = new AvatarRuntime(new AibouModel
        {
            Avatar = new AvatarDefinition
            {
                Springs = [new() { Joints = [new(0, 0, 0, 100f, Vector3.UnitX, 0), new(2, 0, 0, 0, default, 0)] }],
            },
        }, skeleton);
        var input = new SkeletonPose(skeleton);
        runtime.Evaluate(input, 1f / 60f);
        Quaternion first = runtime.Pose.LocalRotations[0];
        Assert.True(Vector3.Transform(-Vector3.UnitY, first).X > 0f);
        runtime.Evaluate(input, 1f / 60f);
        Assert.NotEqual(first, runtime.Pose.LocalRotations[0]);
        runtime.Seek(input);
        Assert.Equal(Quaternion.Identity, runtime.Pose.LocalRotations[0]);
        runtime.Evaluate(input, 1f / 60f);
        Assert.Equal(first, runtime.Pose.LocalRotations[0]);
    }
}
