using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class SkinningAndInstancingE2ETests
{
    private sealed class SyntheticVrmProvider : IContentProvider
    {
        public string Name => "SyntheticVrm";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream(SampleAssetGenerator.GenerateVrm1HumanoidAvatar()));
    }

    private static (IAibouHost Host, RendererSubsystem Renderer, IContentManager Content, AnimationSubsystem Anim)
        CreateTestHost(bool enableComputeSkinCache, Action<RendererOptions>? configure = null, bool vulkan = false)
    {
        var builder = AibouHostBuilder.Create();
        if (vulkan)
        {
            builder.UseVulkanRhi(o =>
            {
                o.InitialWidth = 128;
                o.InitialHeight = 128;
                o.EnableValidation = true;
            });
        }
        else
        {
            builder.UseD3D12Rhi(o =>
            {
                o.InitialWidth = 128;
                o.InitialHeight = 128;
                o.AdapterPreference = RhiAdapterPreference.Software;
            });
        }
        var host = builder
            .AddContentSystem()
            .AddContentProvider(_ => new SyntheticVrmProvider())
            .AddAnimationSystem(maxInstances: 32)
            .AddStandard3DRenderer(o =>
            {
                o.Width = 128;
                o.Height = 128;
                o.ShadowMapSize = 256;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableBloom = false;
                o.EnableFxaa = false;
                o.EnableComputeSkinCache = enableComputeSkinCache;
                configure?.Invoke(o);
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var anim = host.Services.GetRequiredService<AnimationSubsystem>();
        return (host, renderer, content, anim);
    }

    [Fact]
    public async Task InstancedSkinnedDraws_CollapseDrawCallsAndRenderZeroAlloc()
    {
        var (host, renderer, content, anim) = CreateTestHost(enableComputeSkinCache: false);
        using (host)
        {
            var modelHandle = await content.LoadModelAsync("mem://avatar.vrm");
            Assert.True(content.TryGetModel(modelHandle, out var model) && model is not null);

            const int characterCount = 16;
            for (int i = 0; i < characterCount; i++)
            {
                DeformationHandle deform = anim.CreateInstance(model!.Skeleton, morphTargetCount: 1);
                anim.PlayClip(deform, model.Animations[0], loop: true);
                float x = (i % 4 - 1.5f) * 1.5f;
                float z = (i / 4 - 1.5f) * 1.5f;
                renderer.Scene.AddInstance(model.Meshes[0], model.Materials[0], Matrix4x4.CreateTranslation(x, 0f, z), deformation: deform);
            }

            renderer.Scene.Camera.Position = new Vector3(0f, 2f, 10f);
            renderer.Scene.Camera.Target = Vector3.Zero;

            // Warmup
            host.RunFrames(6);

            Assert.Equal(characterCount, renderer.UniqueSkinnedPalettesLastFrame);
            // 16 skinned characters across DepthPre + 4x CSM + Main + Outline (~112 unbatched draws) must collapse to <= 16 total draws!
            Assert.True(renderer.DrawCallsLastFrame <= 16,
                $"Expected instanced skinned batching to collapse 16 characters to <= 16 total draws, got {renderer.DrawCallsLastFrame}");

            long before = GC.GetAllocatedBytesForCurrentThread();
            host.RunFrames(10);
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
        }
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 5)]
    [InlineData(true, false, 5)]
    [InlineData(false, true, 5)]
    [InlineData(true, true, 5)]
    public void ExtendedSkinInfluence_ChangesRenderedPixelsInVertexAndComputePaths(bool cache, bool vulkan, int extraCount)
    {
        if (vulkan && !VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }
        var (host, renderer, _, animation) = CreateTestHost(cache, options =>
        {
            options.EnableMotionBlur = true;
            options.MotionBlurIntensity = 1f;
            options.MotionBlurMaxVelocity = 0.25f;
        }, vulkan);
        using (host)
        {
            var content = host.Services.GetRequiredService<ContentManager>();
            var device = host.Services.GetRequiredService<IRhiDevice>();
            const int movingJointIndex = 256;
            SkeletonJoint[] joints = Enumerable.Range(0, movingJointIndex + 1)
                .Select(i => new SkeletonJoint { Name = $"joint{i}" }).ToArray();
            var skeleton = content.RegisterSkeleton(new AibouSkeleton { Joints = joints });
            DeformationHandle pose = animation.CreateInstance(skeleton);
            var box = LightingTestMeshes.CreateBox(0.5f, 0.5f, 0.5f);
            var ranges = new AibouSkinInfluenceRange[box.Vertices.Length];
            var extras = new AibouSkinInfluence[box.Vertices.Length * extraCount];
            float stationaryWeight = 0.8f / (3 + extraCount);
            for (int i = 0; i < box.Vertices.Length; i++)
            {
                box.Vertices[i].BoneIndex0 = 0;
                box.Vertices[i].BoneIndex1 = 1;
                box.Vertices[i].BoneIndex2 = 2;
                box.Vertices[i].BoneIndex3 = 3;
                box.Vertices[i].BoneWeights = new Vector4(stationaryWeight);
                int offset = i * extraCount;
                ranges[i] = new AibouSkinInfluenceRange { Offset = (uint)offset, Count = (uint)extraCount };
                for (int j = 0; j < extraCount - 1; j++)
                {
                    extras[offset + j] = new AibouSkinInfluence { BoneIndex = (uint)(4 + j), Weight = stationaryWeight };
                }
                extras[offset + extraCount - 1] = new AibouSkinInfluence { BoneIndex = movingJointIndex, Weight = 0.2f };
            }
            var mesh = content.RegisterMesh(new AibouMesh
            {
                Vertices = box.Vertices,
                Indices = box.Indices,
                Bounds = box.Bounds,
                SkinInfluenceRanges = ranges,
                SkinInfluences = extras
            });
            var material = content.RegisterMaterial(new AibouMaterial
            {
                ShadingModel = MaterialShadingModel.Unlit,
                Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One }
            });
            renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity, deformation: pose);
            renderer.Scene.SunLight.CastsShadows = false;
            renderer.Scene.Camera.Position = new Vector3(0f, 0f, 6f);
            renderer.Scene.Camera.Target = Vector3.Zero;

            byte[] baseline = new byte[128 * 128 * 4];
            byte[] moved = new byte[baseline.Length];
            host.RunFrames(3);
            Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), baseline, out _, out _));
            Assert.Equal(cache ? 1 : 0, renderer.SkinCacheMeshesLastFrame);
            animation.SetJointLocalOverride(pose, movingJointIndex,
                new Transform(new Vector3(2f, 0f, 0f), Quaternion.Identity, Vector3.One));
            host.RunFrames(1);
            Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), moved, out _, out _));
            (int MinX, int MaxX) baselineBounds = GetSilhouetteBounds(baseline);
            (int MinX, int MaxX) movedBounds = GetSilhouetteBounds(moved);
            float baselineCenter = (baselineBounds.MinX + baselineBounds.MaxX) * 0.5f;
            float movedCenter = (movedBounds.MinX + movedBounds.MaxX) * 0.5f;
            float actualDisplacement = movedCenter - baselineCenter;
            float expectedDisplacement = 0.4f * 64f /
                (6f * MathF.Tan(renderer.Scene.Camera.FovYRadians * 0.5f));
            Assert.InRange(actualDisplacement, expectedDisplacement - 1.5f, expectedDisplacement + 1.5f);

            (int MinX, int MaxX) motionBounds = GetForegroundBounds(moved);
            int expectedCurrentMinX = baselineBounds.MinX + (int)MathF.Round(expectedDisplacement);
            Assert.True(motionBounds.MinX < expectedCurrentMinX,
                $"Expected previous-palette motion blur to extend left of the current silhouette; " +
                $"motion minX={motionBounds.MinX}, current minX≈{expectedCurrentMinX}, cache={cache}.");

            byte[] settled = new byte[moved.Length];
            host.RunFrames(2);
            Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), settled, out _, out _));
            (int MinX, int MaxX) settledSilhouette = GetSilhouetteBounds(settled);
            Assert.Equal(movedBounds, settledSilhouette);
            (int MinX, int MaxX) settledForeground = GetForegroundBounds(settled);
            Assert.InRange(settledForeground.MinX, settledSilhouette.MinX - 1, settledSilhouette.MinX);
            Assert.InRange(settledForeground.MaxX, settledSilhouette.MaxX, settledSilhouette.MaxX + 1);
        }
    }

    private static (int MinX, int MaxX) GetSilhouetteBounds(ReadOnlySpan<byte> pixels)
    {
        int minX = 128;
        int maxX = -1;
        for (int y = 0; y < 128; y++)
        {
            for (int x = 0; x < 128; x++)
            {
                int offset = (y * 128 + x) * 4;
                if (pixels[offset] <= 160 || pixels[offset + 1] <= 160 || pixels[offset + 2] <= 160)
                {
                    continue;
                }
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
            }
        }
        Assert.True(maxX >= minX, "Expected the rendered mesh silhouette to contain pixels.");
        return (minX, maxX);
    }

    private static (int MinX, int MaxX) GetForegroundBounds(ReadOnlySpan<byte> pixels)
    {
        int minX = 128;
        int maxX = -1;
        int backgroundR = pixels[0];
        int backgroundG = pixels[1];
        int backgroundB = pixels[2];
        for (int y = 0; y < 128; y++)
        {
            for (int x = 0; x < 128; x++)
            {
                int offset = (y * 128 + x) * 4;
                int colorDelta = Math.Abs(pixels[offset] - backgroundR)
                    + Math.Abs(pixels[offset + 1] - backgroundG)
                    + Math.Abs(pixels[offset + 2] - backgroundB);
                if (colorDelta <= 40)
                {
                    continue;
                }
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
            }
        }
        Assert.True(maxX >= minX, "Expected the rendered image to contain foreground pixels.");
        return (minX, maxX);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PrimitiveStreams_ApplyAllThirtyTwoTargetsWithOneBonePalette(bool cache)
    {
        var (host, renderer, _, animation) = CreateTestHost(cache);
        using (host)
        {
            var content = host.Services.GetRequiredService<ContentManager>();
            var device = host.Services.GetRequiredService<IRhiDevice>();
            var pose = animation.CreateInstance(content.RegisterSkeleton(new AibouSkeleton { Joints = [new()] }));
            var box = LightingTestMeshes.CreateBox(0.5f, 0.5f, 0.5f);
            var displacement = new Vector3[box.Vertices.Length];
            Array.Fill(displacement, Vector3.UnitX / 16f);
            foreach (ref var vertex in box.Vertices.AsSpan())
            {
                vertex.BoneWeights = Vector4.UnitX;
            }

            var targets = new AibouMorphTarget[32];
            Array.Fill(targets, new AibouMorphTarget { PositionDeltas = displacement });
            var mesh = content.RegisterMesh(new AibouMesh
            {
                Vertices = box.Vertices,
                Indices = box.Indices,
                Bounds = box.Bounds,
                MorphTargets = targets
            });
            var material = content.RegisterMaterial(new AibouMaterial
            {
                ShadingModel = MaterialShadingModel.Unlit,
                Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One }
            });
            var moving = animation.CreateMorphStream(pose, targets.Length);
            var still = animation.CreateMorphStream(pose, targets.Length);
            renderer.Scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(-2f, 0f, 0f), deformation: moving);
            renderer.Scene.Camera.Position = new Vector3(0f, 0f, 6f);
            renderer.Scene.Camera.Target = Vector3.Zero;
            byte[] pixels = new byte[128 * 128 * 4];
            const int center = (64 * 128 + 64) * 4;
            host.RunFrames(3);
            Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out _, out _));
            byte background = pixels[center];
            int singleGeometryDraws = renderer.DrawCallsLastFrame - renderer.ShadowDrawsLastFrame;
            renderer.Scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(2f, 0f, 0f), deformation: still);
            host.RunFrames(3);
            Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out _, out _));
            int stationaryRightEdge = GetSilhouetteBounds(pixels).MaxX;
            Assert.True(stationaryRightEdge > 64);
            for (int i = 0; i < targets.Length; i++)
            {
                animation.SetMorphWeightOverride(moving, i, 1f);
            }
            host.RunFrames(3);
            Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out _, out _));
            Assert.True(pixels[center] > background + 32);
            Assert.Equal(stationaryRightEdge, GetSilhouetteBounds(pixels).MaxX);
            Assert.Equal(0, renderer.DrawsDroppedLastFrame);
            if (!cache)
            {
                Assert.Equal(singleGeometryDraws, renderer.DrawCallsLastFrame - renderer.ShadowDrawsLastFrame);
            }
            Assert.Equal(1, renderer.UniqueSkinnedPalettesLastFrame);
            Assert.Equal(cache ? 2 : 0, renderer.SkinCacheMeshesLastFrame);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComputeSkinCache_UsesSceneAndVertexCapacityBeyond2048Pairs(bool tinyCache)
    {
        var (host, renderer, _, animation) = CreateTestHost(true, o =>
        {
            if (tinyCache)
            {
                o.SkinCacheVertexCapacity = 1;
            }
        });
        using (host)
        {
            var content = host.Services.GetRequiredService<ContentManager>();
            var skeleton = content.RegisterSkeleton(new AibouSkeleton { Joints = [new()] });
            var material = content.RegisterMaterial(new AibouMaterial { ShadingModel = MaterialShadingModel.Unlit });
            var poses = new DeformationHandle[30];
            for (int i = 0; i < poses.Length; i++)
            {
                poses[i] = animation.CreateInstance(skeleton);
            }

            for (int i = 0; i < 70; i++)
            {
                var mesh = content.RegisterMesh(LightingTestMeshes.CreateBox(0.1f, 0.1f, 0.1f));
                foreach (var pose in poses)
                {
                    renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity, deformation: pose);
                }
            }
            renderer.Scene.SunLight.CastsShadows = false;
            host.RunFrames(2);
            Assert.Equal(tinyCache ? 0 : 2100, renderer.SkinCacheMeshesLastFrame);
            Assert.Equal(tinyCache ? 2100 : 0, renderer.SkinCacheCapacityFallbacksLastFrame);
            Assert.Equal(0, renderer.DrawsDroppedLastFrame);
        }
    }

    [Fact]
    public void Staging_ReordersChangedMaterialsAndRebuildsAfterSlotReuse()
    {
        var (host, renderer, _, animation) = CreateTestHost(false);
        using (host)
        {
            var content = host.Services.GetRequiredService<ContentManager>();
            var skeleton = content.RegisterSkeleton(new AibouSkeleton { Joints = [new()] });
            var mesh = content.RegisterMesh(LightingTestMeshes.CreateBox(0.5f, 0.5f, 0.5f));
            var a = content.RegisterMaterial(new AibouMaterial { ShadingModel = MaterialShadingModel.Unlit });
            var b = content.RegisterMaterial(new AibouMaterial { ShadingModel = MaterialShadingModel.Unlit });
            var scene = renderer.Scene;
            scene.Camera.Position = new Vector3(0, 0, 6);
            scene.Camera.Target = Vector3.Zero;
            var first = scene.AddInstance(mesh, b, Matrix4x4.Identity, deformation: animation.CreateInstance(skeleton));
            var middle = scene.AddInstance(mesh, a, Matrix4x4.Identity, deformation: animation.CreateInstance(skeleton));
            scene.AddInstance(mesh, b, Matrix4x4.Identity, deformation: animation.CreateInstance(skeleton));
            host.RunFrames(2);
            Assert.Equal(3, renderer.UniqueSkinnedPalettesLastFrame);
            int twoMaterials = renderer.DrawCallsLastFrame;
            Assert.True(scene.SetMaterial(first, a));
            Assert.True(scene.SetMaterial(middle, b));
            host.RunFrames(1);
            Assert.Equal(twoMaterials, renderer.DrawCallsLastFrame);
            Assert.True(scene.RemoveInstance(middle));
            host.RunFrames(1);
            Assert.Equal(2, renderer.UniqueSkinnedPalettesLastFrame);
            scene.AddInstance(mesh, a, Matrix4x4.Identity, deformation: animation.CreateInstance(skeleton));
            host.RunFrames(1);
            Assert.Equal(3, renderer.UniqueSkinnedPalettesLastFrame);
            Assert.Equal(twoMaterials, renderer.DrawCallsLastFrame);
        }
    }

    [Fact]
    public void MatrixBudget_DropsDrawsIndependentlyOfPaletteCountAndResets()
    {
        var (host, renderer, _, animation) = CreateTestHost(false, o => o.MaxBoneMatricesPerFrame = 4);
        using (host)
        {
            var content = host.Services.GetRequiredService<ContentManager>();
            var skeleton = content.RegisterSkeleton(new AibouSkeleton { Joints = [new()] });
            var mesh = content.RegisterMesh(LightingTestMeshes.CreateBox(0.5f, 0.5f, 0.5f));
            var material = content.RegisterMaterial(new AibouMaterial { ShadingModel = MaterialShadingModel.Unlit });
            renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity, deformation: animation.CreateInstance(skeleton));
            renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity, deformation: animation.CreateInstance(skeleton));
            host.RunFrames(2);
            Assert.Equal(1, renderer.UniqueSkinnedPalettesLastFrame);
            Assert.Equal(4, renderer.BoneMatrixCapacity);
            Assert.Equal(4, renderer.BoneMatricesUsedLastFrame);
            Assert.True(renderer.SkinnedDrawsDroppedLastFrame > 0);
            Assert.Equal(0, renderer.PaletteLimitDropsLastFrame);
            Assert.Equal(renderer.SkinnedDrawsDroppedLastFrame, renderer.MatrixLimitDropsLastFrame);
            Assert.Equal(renderer.SkinnedDrawsDroppedLastFrame, renderer.DrawsDroppedLastFrame);
            renderer.Scene.GetInstancesSpan()[1].Deformation = renderer.Scene.GetInstancesSpan()[0].Deformation;
            host.RunFrames(1);
            Assert.Equal(0, renderer.SkinnedDrawsDroppedLastFrame);
            Assert.Equal(0, renderer.MatrixLimitDropsLastFrame);
        }
    }

    [Fact]
    public async Task ComputeSkinCache_PreSkinsMeshesOncePerFrame_ZeroAlloc()
    {
        var (host, renderer, content, anim) = CreateTestHost(enableComputeSkinCache: true);
        using (host)
        {
            var modelHandle = await content.LoadModelAsync("mem://avatar.vrm");
            Assert.True(content.TryGetModel(modelHandle, out var model) && model is not null);
            Assert.True(content.TryGetMesh(model!.Meshes[0], out var mesh) && mesh is not null);

            const int characterCount = 4;
            for (int i = 0; i < characterCount; i++)
            {
                DeformationHandle deform = anim.CreateInstance(model.Skeleton, morphTargetCount: 1);
                anim.PlayClip(deform, model.Animations[0], loop: true);
                renderer.Scene.AddInstance(model.Meshes[0], model.Materials[0], Matrix4x4.CreateTranslation((i - 1.5f) * 1.5f, 0f, 0f), deformation: deform);
            }

            renderer.Scene.Camera.Position = new Vector3(0f, 1.5f, 6f);
            renderer.Scene.Camera.Target = Vector3.Zero;

            // Warmup
            host.RunFrames(6);

            Assert.Equal(characterCount, renderer.SkinCacheMeshesLastFrame);
            Assert.Equal((uint)(characterCount * mesh!.Vertices.Length), renderer.SkinCacheVerticesLastFrame);

            long before = GC.GetAllocatedBytesForCurrentThread();
            host.RunFrames(10);
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
        }
    }
}
