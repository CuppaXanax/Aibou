using System.Diagnostics.Metrics;
using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Skinning;
using Aibou.Rendering.VirtualGeometry;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Aibou.Content.VirtualGeometry;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class RenderingCompositionTests
{
    private sealed class CountingShaderCompiler : IShaderCompiler
    {
        internal int CompileCount { get; private set; }

        public ShaderCompileResult Compile(ShaderCompileRequest request)
        {
            CompileCount++;
            return new ShaderCompileResult([], "test", FromCache: false);
        }
    }

    [Fact]
    public void RenderPassRecipe_InsertsReplacesAndRemovesByName()
    {
        using var recipe = new RenderPassRecipe();
        recipe.Add(new ProbePass("A"));
        recipe.Add(new ProbePass("B"));

        Assert.True(recipe.InsertBefore("B", new ProbePass("BeforeB")));
        Assert.True(recipe.Replace("A", new ProbePass("ReplacedA")));
        Assert.True(recipe.Remove("B"));
        Assert.Equal(["ReplacedA", "BeforeB"], recipe.Passes.Select(static p => p.Name));
    }

    [Fact]
    public void SceneCapacityMatchesThePackedHandleRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RenderScene(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RenderScene(ushort.MaxValue + 1));
        Assert.Equal(ushort.MaxValue, new RenderScene(ushort.MaxValue).Capacity);
        var scene = new RenderScene(1);
        uint id = scene.AddInstance(default, default, Matrix4x4.Identity);
        Assert.Throws<InvalidOperationException>(() => scene.AddInstance(default, default, Matrix4x4.Identity));
        scene.RemoveInstance(id);
        Assert.NotEqual(id, scene.AddInstance(default, default, Matrix4x4.Identity));
    }

    [Fact]
    public void FallbackDrawConstants_ClearFieldsFromThePreviousMaterialDraw()
    {
        uint[] constants = new uint[40];
        Array.Fill(constants, uint.MaxValue);
        var fallback = new DrawRootConstants
        {
            BaseColor = Vector4.One,
            MToonParams = new Vector4(0f, 0f, 0f, 1f)
        };
        DrawBatchEncoder.PackFallbackConstants(in fallback, constants);
        foreach (uint value in constants.AsSpan(24))
        {
            Assert.Equal(0u, value);
        }
        Assert.NotEqual(uint.MaxValue, constants[0]);
    }

    [Fact]
    public void RendererOptions_ValidateRejectsInvalidDimensionsAndUploadCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RendererOptions { Width = 0 }.Validate());
        Assert.Throws<ArgumentException>(() => new RendererOptions { InternalWidth = 100 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RendererOptions { MaxContentUploadsPerFrame = -1 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RendererOptions { MaxShadowedSpotLights = -1 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RendererOptions { MaxShadowedSpotLights = ClusterMath.MaxSupportedLocalShadowSlots + 1 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RendererOptions { LocalShadowSlotBudget = ClusterMath.MaxSupportedLocalShadowSlots + 1 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RendererOptions { MaxSkinnedPalettesPerFrame = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RendererOptions { MaxBoneMatricesPerFrame = -1 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RendererOptions { MaxBoneMatricesPerFrame = int.MaxValue }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Aibou.Core.Hosting.AibouHostBuilder.Create().AddUiOverlay(0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Aibou.Core.Hosting.AibouHostBuilder.Create().AddUiOverlay(int.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RendererOptions { SkinCacheVertexCapacity = uint.MaxValue }.Validate());
    }

    [Fact]
    public void QueuedOnlyMeshFirstUse_RequiresDrainAndDoesNotUploadInline()
    {
        Assert.Throws<ArgumentException>(() =>
            new RendererOptions { MeshFirstUse = MeshFirstUsePolicy.QueuedOnly, MaxContentUploadsPerFrame = 0 }.Validate());
        Assert.Throws<ArgumentException>(() =>
            new RendererOptions { MeshFirstUse = MeshFirstUsePolicy.QueuedOnly, UseDefault3DPasses = false }.Validate());
        using (var noContentDevice = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = new NullWebGpuBridge()
        }))
        {
            Assert.Throws<ArgumentException>(() =>
                new RendererSubsystem(new RendererOptions { MeshFirstUse = MeshFirstUsePolicy.QueuedOnly }, noContentDevice));
        }

        var bridge = new NullWebGpuBridge();
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = bridge
        });
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        AssetHandle<AibouMesh> handle = content.RegisterMesh(new AibouMesh
        {
            Vertices = [new(), new(), new()],
            Indices = [0, 1, 2]
        });
        using var renderer = new RendererSubsystem(new RendererOptions { MeshFirstUse = MeshFirstUsePolicy.QueuedOnly }, device, content: content);
        using var uploader = new GpuResourceUploader(device, content);
        uploader.Initialize();
        using var palettes = new BonePaletteAllocator(device, 1);
        var encoder = new DrawBatchEncoder(
            renderer, device, content, null, uploader, palettes, 256, MeshFirstUsePolicy.QueuedOnly);
        int buffersBeforeFirstUse = bridge.BuffersCreated;

        Assert.False(encoder.TryGetOrUploadMesh(handle, content.TryGetMesh(handle, out AibouMesh? mesh) ? mesh! : throw new InvalidOperationException(),
            out _));
        Assert.Equal(buffersBeforeFirstUse, bridge.BuffersCreated);

        Assert.True(uploader.EnsureMeshUploaded(handle.Id, mesh!));
        Assert.True(encoder.TryGetOrUploadMesh(handle, mesh!, out GpuMeshRecord uploaded));
        Assert.True(uploaded.Uploaded);
    }

    [Fact]
    public void GeometryDecomposition_ProducesCornersAndFrustumCulls()
    {
        var decomposition = new GeometryDecomposition(new BoundingBox(new Vector3(-1), new Vector3(1)));
        Span<Vector3> corners = stackalloc Vector3[8];
        decomposition.GetCorners(corners);
        Assert.Equal(new Vector3(-1), corners[0]);
        Assert.Equal(new Vector3(1), corners[7]);

        CameraState camera = CameraState.CreateDefault();
        camera.UpdateMatrices(0, false);
        Assert.True(decomposition.Intersects(RenderView.FromCamera(camera)));
    }

    [Fact]
    public void SurfaceModifiers_ExpandFrustumBoundsAndRejectVisibilityBypasses()
    {
        var shader = new ShaderAsset(90, "Test/Wave", ShaderFeatureFlags.None, ShadingModelId.Pbr);
        shader.ConfigureSurfaceModule("Generated/TestWave", "hlsl", "wgsl", 2f, hasCoverage: false, hasEvaluator: true);
        var material = new MaterialInstance(new MaterialTemplate("Test/Wave", shader, ShadingModelId.Pbr));
        var coverageShader = new ShaderAsset(92, "Test/Coverage", ShaderFeatureFlags.None, ShadingModelId.Pbr);
        coverageShader.ConfigureSurfaceModule(
            "Generated/TestCoverage", "coverage hlsl", "coverage wgsl", 0f, hasCoverage: true, hasEvaluator: true);
        var lightShader = new ShaderAsset(93, "Test/Light", ShaderFeatureFlags.None, ShadingModelId.Pbr);
        lightShader.ConfigureSurfaceModule(
            "Generated/TestLight", "light hlsl", "light wgsl", 0f,
            hasCoverage: false, hasEvaluator: false, hasLightEvaluator: true);
        var coverageMaterial = new MaterialInstance(
            new MaterialTemplate("Test/Coverage", coverageShader, ShadingModelId.Pbr));
        var mesh = new AibouMesh
        {
            Vertices = [new(), new(), new()],
            Indices = [0, 1, 2],
            Bounds = new BoundingBox(new Vector3(-1f), new Vector3(1f))
        };
        var instance = new RenderInstance
        {
            Active = true,
            WorldMatrix = Matrix4x4.CreateTranslation(3.5f, 0f, 0f)
        };
        FrustumPlanes frustum = FrustumPlanes.FromViewProjection(Matrix4x4.Identity);

        Assert.False(SceneDrawDispatcher.IntersectsMesh(in frustum, mesh, in instance, material: null));
        Assert.True(SceneDrawDispatcher.IntersectsMesh(in frustum, mesh, in instance, material));
        RenderInstance deformed = instance;
        deformed.Deformation = new Aibou.Core.Deformation.DeformationHandle(1);
        deformed.WorldMatrix = Matrix4x4.CreateTranslation(100f, 0f, 0f);
        Assert.True(float.IsPositiveInfinity(
            DrawBatchEncoder.GetExpandedLocalBoundsRadius(mesh, in deformed, material)));
        Assert.True(SceneDrawDispatcher.IntersectsMesh(in frustum, mesh, in deformed, material));
        Assert.True(DrawBatchEncoder.RequiresVertexModifier(material));
        Assert.True(DrawBatchEncoder.RequiresMaterialSurface(material));
        Assert.False(PipelineVariantCache.IsMeshShaderCompatible(shader));
        Assert.True(PipelineVariantCache.IsMeshShaderCompatible(
            new ShaderAsset(91, "Test/Stock", ShaderFeatureFlags.None, ShadingModelId.Pbr)));
        Assert.False(DrawBatchEncoder.RequiresVertexModifier(coverageMaterial));
        Assert.True(DrawBatchEncoder.RequiresMaterialSurface(coverageMaterial));
        Assert.False(PipelineVariantCache.IsMeshShaderCompatible(coverageShader));
        Assert.Equal(mesh.Bounds.Extents.Length() + 2f,
            DrawBatchEncoder.GetExpandedLocalBoundsRadius(mesh, in instance, material), precision: 5);

        using var pass = new VirtualizedGeometryPass(16, 16);
        Assert.Throws<NotSupportedException>(() => pass.Initialize(
            null!, null!, new VirtualGeometryMesh(), maxResidentPages: 0, materialShader: coverageShader));
        Assert.Throws<NotSupportedException>(() => pass.Initialize(
            null!, null!, new VirtualGeometryMesh(), maxResidentPages: 0, materialShader: lightShader));
    }

    [Fact]
    public void RenderGraphCost_ReportsBareFloor()
    {
        var cost = new RenderGraphCost(0, 0, 0, 0, 0);
        Assert.True(cost.IsBare);
    }

    [Fact]
    public void BareRenderer_AllocatesNoThreeDimensionalGpuResourcesOrLargeStaging()
    {
        var bridge = new NullWebGpuBridge();
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = bridge
        });
        int buffersBefore = bridge.BuffersCreated;
        int texturesBefore = bridge.TexturesCreated;
        int pipelinesBefore = bridge.PipelinesCreated;
        var compiler = new CountingShaderCompiler();
        using var frameArena = new LinearArena(1024);
        var frameContext = new FrameContext(frameArena);
        var options = new RendererOptions { UseDefault3DPasses = false };
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        using (var renderer = new RendererSubsystem(options, device, compiler: compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter()))
        {
            renderer.Initialize(new EmptyServiceProvider());
            long managedStartupBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            int nativeStartupBuffers = bridge.BuffersCreated - buffersBefore;
            int nativeStartupTextures = bridge.TexturesCreated - texturesBefore;
            int nativeStartupPipelines = bridge.PipelinesCreated - pipelinesBefore;
            Assert.True(managedStartupBytes < 1024 * 1024,
                $"Bare renderer startup allocated {managedStartupBytes / 1024d:F0} KiB.");
            Assert.Equal(0, renderer.UniqueSkinnedPalettesLastFrame);
            Assert.Equal(0, renderer.RenderGraphPassesCount);
            Assert.Equal(0, nativeStartupBuffers);
            Assert.Equal(0, nativeStartupTextures);
            Assert.Equal(0, nativeStartupPipelines);
            Assert.Equal(0, compiler.CompileCount);
            renderer.Tick(frameContext);
            renderer.Tick(frameContext);
            AllocationGate.AssertZeroAllocation(() => renderer.Tick(frameContext),
                warmupFrames: 15, measuredFrames: 30);
            Assert.True(renderer.RendererMetrics.CpuFrameMilliseconds > 0);
            Assert.True(renderer.RendererMetrics.ManagedAllocatedBytesLastFrame >= 0);
            Assert.Equal(0, renderer.RendererMetrics.GpuAssetResidentBytes);
            Assert.Equal(0, compiler.CompileCount);
        }
    }

    [Fact]
    public void DefaultRenderPassComposition_IsCustomizableBeforeGraphOwnership()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = new NullWebGpuBridge()
        });
        var options = new RendererOptions
        {
            MaxSceneInstances = 4,
            EnableSky = false,
            EnableProbeGi = true,
            EnableSsao = false,
            MaxShadowedSpotLights = 0
        }.ConfigureDefault3DRecipe(recipe =>
        {
            Assert.True(recipe.Remove("MainGeometryPass"));
            recipe.Add(new ProbePass("CustomMain"));
        });
        using var renderer = new RendererSubsystem(options, device);
        RenderPassComposition composition = DefaultRenderPassComposer.Compose(renderer, options, device);
        using (composition.Recipe)
        {
            Assert.DoesNotContain(composition.Recipe.Passes, pass => pass.Name == "MainGeometryPass");
            Assert.Contains(composition.Recipe.Passes, pass => pass.Name == "CustomMain");
            Assert.All(composition.Recipe.Passes, pass => Assert.True(Enum.IsDefined(pass.Scope), $"{pass.Name} has an undefined render scope."));
            Assert.Contains(composition.Recipe.Passes,
                pass => pass.Name == "ReflectiveShadowMapPass" && pass.Scope == RenderPassScope.BeforeViews);
            Assert.Contains(composition.Recipe.Passes,
                pass => pass.Name == "ProbeGiUpdatePass" && pass.Scope == RenderPassScope.BeforeViews);
        }
    }

    [Fact]
    public void DefaultComposition_SeparatesSkyBakeScopeAndEnablesDirectionalShadowRecording()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = new NullWebGpuBridge()
        });
        var options = new RendererOptions
        {
            MaxSceneInstances = 4,
            EnableSky = true,
            EnableProbeGi = false,
            EnableSsao = false,
            MaxShadowedSpotLights = 0
        };
        using var renderer = new RendererSubsystem(options, device);
        RenderPassComposition composition = DefaultRenderPassComposer.Compose(renderer, options, device);
        using (composition.Recipe)
        {
            var skyBake = Assert.IsType<SkyIblBakePass>(
                Assert.Single(composition.Recipe.Passes, pass => pass.Name == "SkyIblBakePass"));
            var shadowMap = Assert.IsType<ShadowMapPass>(
                Assert.Single(composition.Recipe.Passes, pass => pass.Name == "ShadowMapPass"));

            Assert.NotEqual(skyBake.Scope, shadowMap.Scope);
            Assert.True(shadowMap.CanRecordConcurrently);
            Assert.IsAssignableFrom<IAsyncComputeIndependentPass>(shadowMap);
        }
    }

    [Fact]
    public void GpuAssetResidency_TracksMeshBuffersAndReturnsToZeroOnDispose()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = new NullWebGpuBridge()
        });
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        var uploader = new GpuResourceUploader(device, content);
        uploader.Initialize();

        var mesh = new AibouMesh
        {
            Vertices = [new(), new(), new()],
            Indices = [0, 1, 2],
            MorphTargets = [new(), new()]
        };
        var meshHandle = content.RegisterMesh(mesh);
        Assert.True(uploader.EnsureMeshUploaded(meshHandle.Id, mesh));
        long expectedBytes = 16L + 8L + 3L * Unsafe.SizeOf<AibouVertex>() + 3L * sizeof(uint) + 3L * 16;
        expectedBytes += 2L * 3 * 2 * 16; // Two targets, three vertices, position and normal float4s.
        Assert.Equal(expectedBytes, uploader.ResidentBytes);
        Assert.Equal(6, uploader.ResidentResources);

        AssetHandle<AibouTexture> texture = content.RegisterTexture(new AibouTexture
        {
            Width = 2,
            Height = 2,
            RgbaPixels = new byte[16]
        });
        Assert.True(uploader.EnsureTextureUploaded(texture, generateMips: false).IsValid);
        Assert.Equal(expectedBytes + 16, uploader.ResidentBytes);
        Assert.Equal(7, uploader.ResidentResources);
        // Shared zero morph/influence buffers are renderer storage, not content assets.
        Assert.Equal(expectedBytes - 8, content.GpuResidentBytes);
        Assert.True(uploader.EnsureTextureUploaded(texture, generateMips: true).IsValid);
        Assert.Equal(expectedBytes - 8 + 20, content.GpuResidentBytes);

        uploader.Dispose();
        Assert.Equal(0, content.GpuResidentBytes);
        Assert.Equal(0, uploader.ResidentBytes);
        Assert.Equal(0, uploader.ResidentResources);
    }

    [Fact]
    public void RendererMetrics_AreIsolatedAcrossSeparateHosts()
    {
        using var firstDevice = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = new NullWebGpuBridge()
        });
        using var secondDevice = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = new NullWebGpuBridge()
        });
        using var first = new RendererSubsystem(new RendererOptions { UseDefault3DPasses = false }, firstDevice,
            graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        using var second = new RendererSubsystem(new RendererOptions { UseDefault3DPasses = false }, secondDevice,
            graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());

        Assert.NotSame(first.RendererMetrics, second.RendererMetrics);
        Assert.NotEqual(first.RendererMetrics.InstanceId, second.RendererMetrics.InstanceId);
        Assert.NotSame(first.BuiltInShaderSources, second.BuiltInShaderSources);
        string firstShader = first.BuiltInShaderSources!.MainScene;
        string secondShader = second.BuiltInShaderSources!.MainScene;
        Assert.Equal(firstShader, secondShader);
        Assert.NotSame(firstShader, secondShader);
        Assert.Same(firstShader, first.BuiltInShaderSources!.MainScene);
        first.RendererMetrics.UpdateGpuResidency(128, 2);
        second.RendererMetrics.UpdateGpuResidency(512, 3);
        Assert.Equal(128, first.RendererMetrics.GpuAssetResidentBytes);
        Assert.Equal(512, second.RendererMetrics.GpuAssetResidentBytes);

        var observed = new Dictionary<string, long>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "Aibou.Rendering")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            if (instrument.Name != "aibou.render.assets.gpu.resident.bytes")
            {
                return;
            }

            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "renderer.id")
                {
                    observed[(string)tag.Value!] = measurement;
                }
            }
        });
        listener.Start();
        listener.RecordObservableInstruments();
        Assert.Equal(128, observed[first.RendererMetrics.InstanceId]);
        Assert.Equal(512, observed[second.RendererMetrics.InstanceId]);

        first.Shutdown();
        Assert.Equal(512, second.RendererMetrics.GpuAssetResidentBytes);
        second.Shutdown();
    }

    [Fact]
    public void RenderScene_ValidatesActiveLightCountsAgainstShaderCapacities()
    {
        Assert.Equal(RenderScene.MaxViews, FrameObjectUploader.MaxViewsPerFrame);
        Assert.Equal(RenderScene.MaxLocalLights,
            (int)Aibou.Rendering.Shaders.Modules.Lighting.LocalLightsModule.MaxLocalLights);
        var scene = new RenderScene();
        scene.ViewCount = RenderScene.MaxViews + 1;
        Assert.Throws<InvalidOperationException>(scene.ValidateFrameCapacities);
        scene.ViewCount = 0;
        scene.PointLightCount = RenderScene.MaxLocalLights + 1;
        Assert.Throws<InvalidOperationException>(scene.ValidateFrameCapacities);
        scene.PointLightCount = 0;
        scene.SpotLightCount = -1;
        Assert.Throws<InvalidOperationException>(scene.ValidateFrameCapacities);
    }

    private sealed class ProbePass(string name) : IRenderPass
    {
        public string Name { get; } = name;
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public void Setup(RenderGraphBuilder builder) { }
        public void Execute(RenderGraphContext context) { }
    }

    private sealed class EmptyServiceProvider : IAibouServiceProvider
    {
        public T GetRequiredService<T>() where T : class => throw new InvalidOperationException();
        public T? GetService<T>() where T : class => null;
        public IReadOnlyList<T> GetServices<T>() where T : class => [];
    }
}
