using System.Numerics;
using System.Text;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Memory;
using Aibou.Core.Reload;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Materials;
using Aibou.Rhi.Shaders.Graph;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class HotReloadCoreTests
{
    [Fact]
    public async Task ContentManager_ReloadFromBytes_PreservesHandle_BumpsVersion_AndCascadesTextureToMaterial()
    {
        byte[] texV1 = CreateMinimalBmpRgba(2, 2, 255, 0, 0, 255);
        byte[] texV2 = CreateMinimalBmpRgba(2, 2, 0, 255, 0, 255);
        const string matJson = """
        {
          "version": 1,
          "template": "Aibou/Standard",
          "vectors": { "BaseColor": [1.0, 0.5, 0.25, 1.0] },
          "textures": { "BaseColor": "albedo.bmp" }
        }
        """;

        var provider = new InMemoryProvider();
        provider.Set("materials/albedo.bmp", texV1);
        provider.Set("materials/hero.mat.json", Encoding.UTF8.GetBytes(matJson));

        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        content.RegisterProvider(provider);

        AssetHandle<AibouMaterial> matHandle = await content.LoadMaterialAsync("materials/hero.mat.json");
        Assert.True(content.TryGetMaterial(matHandle, out AibouMaterial? mat));
        Assert.NotNull(mat);
        AssetHandle<AibouTexture> texHandle = mat!.GetTexture(MaterialParameterNames.BaseColor);
        Assert.True(texHandle.IsValid);
        Assert.Equal(1u, content.GetTextureVersion(texHandle));
        Assert.Equal(1u, content.GetMaterialVersion(matHandle));

        // Generation validation: mismatched generation must fail TryGet and return 0 version.
        var staleHandle = new AssetHandle<AibouTexture>(texHandle.Id, texHandle.Generation + 1);
        Assert.False(content.TryGetTexture(staleHandle, out _));
        Assert.Equal(0u, content.GetTextureVersion(staleHandle));

        // Push updated texture bytes remotely (no local filesystem needed).
        bool staged = await content.ReloadFromBytesAsync("materials/albedo.bmp", texV2);
        Assert.True(staged);

        // Before CommitReloads, version is still 1.
        Assert.Equal(1u, content.GetTextureVersion(texHandle));

        var changes = new List<AssetChange>();
        int committed = content.CommitReloads(change => changes.Add(change));

        Assert.Equal(1, committed);
        Assert.Equal(2u, content.GetTextureVersion(texHandle));
        Assert.True(content.TryGetTexture(texHandle, out AibouTexture? reloadedTex));
        Assert.NotNull(reloadedTex);
        // Handle identity unchanged; pixel data updated from red to green.
        Assert.Equal((byte)0, reloadedTex!.RgbaPixels[0]);
        Assert.Equal((byte)255, reloadedTex.RgbaPixels[1]);

        // Texture change + cascaded Material change both emitted.
        Assert.Contains(changes, c => c.Kind == AssetKind.Texture && c.AssetId == texHandle.Id && c.Version == 2u);
        Assert.Contains(changes, c => c.Kind == AssetKind.Material && c.AssetId == matHandle.Id);

        // Steady-state CommitReloads allocates 0 B when nothing is pending.
        AllocationGate.AssertZeroAllocation(() => _ = content.CommitReloads());
    }

    [Fact]
    public async Task ContentManager_RejectsReloadBatchWithoutPublishingAnyAssetKind()
    {
        byte[] textureV1 = CreateMinimalBmpRgba(2, 2, 255, 0, 0, 255);
        byte[] textureV2 = CreateMinimalBmpRgba(8, 8, 0, 255, 0, 255);
        const string materialV1 = """{"version":1,"template":"Aibou/Standard","scalars":{"Roughness":0.8}}""";
        const string materialV2 = """{"version":1,"template":"Aibou/Standard","scalars":{"Roughness":0.2,"Metallic":0.7,"AlphaCutoff":0.5}}""";
        var provider = new InMemoryProvider();
        provider.Set("textures/one.bmp", textureV1);
        provider.Set("materials/one.mat.json", Encoding.UTF8.GetBytes(materialV1));
        var budgets = new MemoryBudgetTracker();
        using var content = new ContentManager(
            new ContentSystemOptions { CacheBudgetPolicy = ContentCacheBudgetPolicy.Reject },
            budgets);
        content.RegisterProvider(provider);

        AssetHandle<AibouTexture> texture = await content.LoadTextureAsync("textures/one.bmp");
        AssetHandle<AibouMaterial> material = await content.LoadMaterialAsync("materials/one.mat.json");
        long residentBytes = content.CpuResidentBytes;
        budgets.SetBudget(MemoryDomain.AssetCache, residentBytes);

        using var cancelledReload = new CancellationTokenSource();
        cancelledReload.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            content.ReloadFromBytesAsync("textures/one.bmp", textureV2, cancelledReload.Token));
        Assert.True(await content.ReloadFromBytesAsync("textures/one.bmp", textureV2));
        Assert.True(await content.ReloadFromBytesAsync("materials/one.mat.json", Encoding.UTF8.GetBytes(materialV2)));
        Assert.Throws<InvalidOperationException>(() => content.CommitReloads());

        Assert.Equal(1u, content.GetTextureVersion(texture));
        Assert.Equal(1u, content.GetMaterialVersion(material));
        Assert.Equal(residentBytes, content.CpuResidentBytes);
        Assert.True(content.TryGetTexture(texture, out AibouTexture? currentTexture));
        Assert.Equal((byte)255, currentTexture!.RgbaPixels[0]);
        Assert.True(content.TryGetMaterial(material, out AibouMaterial? currentMaterial));
        Assert.Equal(0.8f, currentMaterial!.Scalars["Roughness"]);
        content.Dispose();
        Assert.Equal(0, budgets.GetStats(MemoryDomain.AssetCache).CurrentBytes);
    }

    [Fact]
    public async Task GpuResourceUploader_DestroysOldTextureAndUploadsNew_OnVersionBump_AndZeroAllocatesWhenUnchanged()
    {
        byte[] texV1 = CreateMinimalBmpRgba(4, 4, 200, 10, 10, 255);
        byte[] texV2 = CreateMinimalBmpRgba(4, 4, 10, 200, 10, 255);

        var provider = new InMemoryProvider();
        provider.Set("textures/tile.bmp", texV1);

        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        content.RegisterProvider(provider);

        AssetHandle<AibouTexture> texHandle = await content.LoadTextureAsync("textures/tile.bmp");
        using var device = new TrackingFakeRhiDevice();
        using var uploader = new GpuResourceUploader(device, content);

        RhiTextureHandle gpuV1 = uploader.EnsureTextureUploaded(texHandle, generateMips: false);
        Assert.True(gpuV1.IsValid);
        Assert.Equal(1, device.TexturesCreated);
        Assert.Equal(0, device.TexturesDestroyed);

        // Steady-state: unchanged version performs 0 creates, 0 destroys, and 0 B managed allocations.
        int createsBefore = device.TexturesCreated;
        int destroysBefore = device.TexturesDestroyed;
        AllocationGate.AssertZeroAllocation(() =>
        {
            RhiTextureHandle cached = uploader.EnsureTextureUploaded(texHandle, generateMips: false);
            if (cached != gpuV1)
            {
                throw new InvalidOperationException("Unexpected GPU handle change while version is unchanged.");
            }
        });
        Assert.Equal(createsBefore, device.TexturesCreated);
        Assert.Equal(destroysBefore, device.TexturesDestroyed);

        // Reload texture bytes and commit -> version bumps to 2.
        Assert.True(await content.ReloadFromBytesAsync("textures/tile.bmp", texV2));
        Assert.Equal(1, content.CommitReloads());
        Assert.Equal(2u, content.GetTextureVersion(texHandle));

        // Next EnsureTextureUploaded creates a new GPU texture and destroys the old one.
        RhiTextureHandle gpuV2 = uploader.EnsureTextureUploaded(texHandle, generateMips: false);
        Assert.True(gpuV2.IsValid);
        Assert.NotEqual(gpuV1, gpuV2);
        Assert.Equal(2, device.TexturesCreated);
        Assert.Equal(1, device.TexturesDestroyed);
        Assert.Contains(gpuV1, device.DestroyedTextures);
    }

    [Fact]
    public async Task MaterialRegistry_UpdatesMaterialInstanceInPlace_WhenMaterialReloads()
    {
        const string matV1 = """
        {
          "version": 1,
          "template": "Aibou/Standard",
          "alphaCutoff": 0.0,
          "scalars": { "Roughness": 0.8 },
          "vectors": { "BaseColor": [1.0, 0.0, 0.0, 1.0] }
        }
        """;
        const string matV2 = """
        {
          "version": 1,
          "template": "Aibou/Standard",
          "alphaCutoff": 0.5,
          "scalars": { "Roughness": 0.2 },
          "vectors": { "BaseColor": [0.0, 0.0, 1.0, 1.0] }
        }
        """;

        var provider = new InMemoryProvider();
        provider.Set("materials/armor.mat.json", Encoding.UTF8.GetBytes(matV1));

        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        content.RegisterProvider(provider);

        AssetHandle<AibouMaterial> matHandle = await content.LoadMaterialAsync("materials/armor.mat.json");
        Assert.True(content.TryGetMaterial(matHandle, out AibouMaterial? loadedV1));

        using var device = new TrackingFakeRhiDevice();
        var compiler = new ToggleableShaderCompiler();
        var shaderLibrary = new ShaderLibrary(device, compiler, includeBuiltInShaders: true, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var registry = new MaterialRegistry(shaderLibrary, content);

        MaterialInstance instanceV1 = registry.Resolve(matHandle, loadedV1!);
        uint versionBefore = instanceV1.Version;
        Assert.Equal(new Vector4(1f, 0f, 0f, 1f), instanceV1.Params.BaseColor);
        Assert.Equal(0.8f, instanceV1.Params.Surface.Y, 4);
        Assert.Equal(ShaderFeatureFlags.None, instanceV1.Features & ShaderFeatureFlags.AlphaTest);

        // Steady-state resolve allocates 0 B when material version is unchanged.
        AllocationGate.AssertZeroAllocation(() => _ = registry.Resolve(matHandle, loadedV1!));

        // Hot-reload material from updated JSON bytes.
        Assert.True(await content.ReloadFromBytesAsync("materials/armor.mat.json", Encoding.UTF8.GetBytes(matV2)));
        Assert.Equal(1, content.CommitReloads());
        Assert.Equal(2u, content.GetMaterialVersion(matHandle));
        Assert.True(content.TryGetMaterial(matHandle, out AibouMaterial? loadedV2));

        MaterialInstance instanceV2 = registry.Resolve(matHandle, loadedV2!);

        // Same MaterialInstance object updated in place!
        Assert.Same(instanceV1, instanceV2);
        Assert.True(instanceV2.Version > versionBefore);
        Assert.Equal(new Vector4(0f, 0f, 1f, 1f), instanceV2.Params.BaseColor);
        Assert.Equal(0.2f, instanceV2.Params.Surface.Y, 4);
        Assert.Equal(ShaderFeatureFlags.AlphaTest, instanceV2.Features & ShaderFeatureFlags.AlphaTest);
    }

    [Fact]
    public void ShaderLibrary_UpdateShaderGraph_PreservesShaderId_SwapsOnlyThatShaderPso_AndRetainsLastKnownGoodOnError()
    {
        using var device = new TrackingFakeRhiDevice();
        var compiler = new ToggleableShaderCompiler();
        var shaderLibrary = new ShaderLibrary(device, compiler, includeBuiltInShaders: true, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());

        const string graphAssetId = "game:shader/hot-reload-test";
        ShaderGraphAsset customV1 = ShaderGraphAsset.Create(
            graphAssetId,
            BuildSolidColorGraph("Custom/HotReloadTest", new Vector3(1f, 0f, 0f)),
            dependencies: [new ShaderGraphDependency("library:old", "textures/old.png")],
            logicalPath: "shaders/hot-reload-test.graph.json");
        ShaderAsset customAsset = shaderLibrary.RegisterShaderGraph(customV1, ShadingModelId.Pbr);
        ushort originalShaderId = customAsset.Id;

        ShaderAsset standardAsset = shaderLibrary.FindByName(ShaderLibrary.StandardTemplateName)!;
        var state = RenderStateKey.Create(RhiCullMode.Back, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual);

        var customPsoKey = new PipelineVariantKey(
            originalShaderId,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            state,
            new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr));

        var standardPsoKey = new PipelineVariantKey(
            standardAsset.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            state,
            new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr));

        RhiPipelineHandle customPsoV1 = shaderLibrary.Pipelines.Get(in customPsoKey);
        RhiPipelineHandle standardPsoV1 = shaderLibrary.Pipelines.Get(in standardPsoKey);
        Assert.True(customPsoV1.IsValid);
        Assert.True(standardPsoV1.IsValid);

        // 1. Valid update: keeps ShaderId, swaps ONLY custom shader's PSO, leaves Standard PSO untouched.
        ShaderGraphAsset customV2 = ShaderGraphAsset.Create(
            graphAssetId,
            BuildSolidColorGraph("Custom/HotReloadTest", new Vector3(0f, 1f, 0f)),
            dependencies: [new ShaderGraphDependency("library:new", "textures/new.png")],
            logicalPath: "shaders/hot-reload-test.graph.json");
        bool updated = shaderLibrary.UpdateShaderGraph(customV2);
        Assert.True(updated);
        Assert.Null(shaderLibrary.Pipelines.LastReloadError);
        Assert.Equal(originalShaderId, shaderLibrary.FindByName("Custom/HotReloadTest")!.Id);
        Assert.Same(customV2, shaderLibrary.FindByName("Custom/HotReloadTest")!.GraphAsset);
        Assert.Equal("shaders/hot-reload-test.graph.json", shaderLibrary.FindByName("Custom/HotReloadTest")!.GraphAsset!.LogicalPath);
        Assert.Equal("library:new", shaderLibrary.FindByName("Custom/HotReloadTest")!.GraphAsset!.Dependencies[0].AssetId);

        RhiPipelineHandle customPsoV2 = shaderLibrary.Pipelines.Get(in customPsoKey);
        RhiPipelineHandle standardPsoAfter = shaderLibrary.Pipelines.Get(in standardPsoKey);
        Assert.NotEqual(customPsoV1, customPsoV2);
        Assert.Equal(standardPsoV1, standardPsoAfter);
        Assert.Contains(customPsoV1, device.DestroyedPipelines);
        Assert.DoesNotContain(standardPsoV1, device.DestroyedPipelines);

        // 2. Failing update: compiler throws -> returns false, records LastReloadError, retains last-known-good PSO!
        compiler.ShouldFail = true;
        ShaderGraphAsset customV3 = ShaderGraphAsset.Create(
            graphAssetId,
            BuildSolidColorGraph("Custom/HotReloadTest", new Vector3(0f, 0f, 1f)),
            dependencies: [new ShaderGraphDependency("library:rejected", "textures/rejected.png")],
            logicalPath: "shaders/hot-reload-test.graph.json");
        bool failedUpdate = shaderLibrary.UpdateShaderGraph(customV3);
        Assert.False(failedUpdate);
        Assert.Same(customV2, shaderLibrary.FindByName("Custom/HotReloadTest")!.GraphAsset);
        Assert.Equal("library:new", shaderLibrary.FindByName("Custom/HotReloadTest")!.GraphAsset!.Dependencies[0].AssetId);
        Assert.NotNull(shaderLibrary.Pipelines.LastReloadError);
        Assert.Contains("Simulated shader compile error", shaderLibrary.Pipelines.LastReloadError, StringComparison.Ordinal);

        // Last-known-good PSO is still active and was NOT destroyed.
        RhiPipelineHandle customPsoStillGood = shaderLibrary.Pipelines.Get(in customPsoKey);
        Assert.Equal(customPsoV2, customPsoStillGood);
        Assert.DoesNotContain(customPsoV2, device.DestroyedPipelines);
    }

    [Fact]
    public void ShaderLibrary_SourceReloadTracksAnimatedCustomMaterialAndOutline_AndRollsBackRejectedEdit()
    {
        using var device = new TrackingFakeRhiDevice();
        var compiler = new ToggleableShaderCompiler();
        var shaderLibrary = new ShaderLibrary(device, compiler, includeBuiltInShaders: true, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        const string graphName = "Custom/AnimatedReload";
        ShaderGraphAsset graphAsset = ShaderGraphAsset.Create(
            "game:shader/animated-reload",
            BuildSolidColorGraph(graphName, new Vector3(1f, 0f, 0f)),
            logicalPath: "shaders/animated-reload.graph.json");
        ShaderAsset customAsset = shaderLibrary.RegisterShaderGraph(graphAsset);
        Assert.Same(graphAsset, customAsset.GraphAsset);
        shaderLibrary.InMemorySources.SetSource(
            "Hlsl/Custom/AnimatedReloadOutline.hlsl",
            "#include <AibouSurface>\n");
        customAsset.AssignPass(ShaderPassId.Outline, new ShaderPassSource
        {
            LogicalPath = "Custom/AnimatedReloadOutline",
            VertexEntryPoint = "OutlineVS",
            PixelEntryPoint = "OutlinePS"
        });
        ShaderAsset aliasAsset = shaderLibrary.RegisterSurfaceShader(
            "Custom/AnimatedReloadAlias",
            ShaderLibrary.GetGeneratedSurfacePath(graphName));
        ShaderAsset standardAsset = shaderLibrary.FindByName(ShaderLibrary.StandardTemplateName)!;
        var material = new MaterialInstance(new MaterialTemplate(customAsset.Name, customAsset, ShadingModelId.Pbr));
        var aliasMaterial = new MaterialInstance(new MaterialTemplate(aliasAsset.Name, aliasAsset, ShadingModelId.Pbr));
        ShaderFeatureFlags animatedFeatures = ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Morph;
        ShaderPermutationKey forwardPermutation =
            material.GetPermutationKey(ShaderPassId.ForwardMain, animatedFeatures);
        ShaderPermutationKey outlinePermutation =
            material.GetPermutationKey(ShaderPassId.Outline, animatedFeatures);
        ShaderPermutationKey aliasPermutation =
            aliasMaterial.GetPermutationKey(ShaderPassId.ForwardMain, animatedFeatures);
        var state = RenderStateKey.Create(RhiCullMode.Back, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual);
        var animatedForward = new PipelineVariantKey(
            customAsset.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            state,
            forwardPermutation);
        var animatedOutline = new PipelineVariantKey(
            customAsset.Id,
            ShaderPassId.Outline,
            PipelineVariantCache.TargetLayoutOutline,
            state,
            outlinePermutation);
        var aliasForward = new PipelineVariantKey(
            aliasAsset.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            state,
            aliasPermutation);
        var standardForward = new PipelineVariantKey(
            standardAsset.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            state,
            new ShaderPermutationKey(animatedFeatures, ShadingModelId.Pbr));

        RhiPipelineHandle forwardV1 = shaderLibrary.Pipelines.Get(in animatedForward);
        RhiPipelineHandle outlineV1 = shaderLibrary.Pipelines.Get(in animatedOutline);
        RhiPipelineHandle aliasV1 = shaderLibrary.Pipelines.Get(in aliasForward);
        RhiPipelineHandle standardV1 = shaderLibrary.Pipelines.Get(in standardForward);
        string surfacePath = $"Hlsl/{ShaderLibrary.GetGeneratedSurfacePath(graphName)}.surface.hlsl";
        Assert.True(shaderLibrary.InMemorySources.TryReadSource(surfacePath, out string originalSource));
        string replacement = originalSource + "\n// accepted edit\n";

        Assert.True(shaderLibrary.TryReloadSource(surfacePath, replacement, out IReadOnlyList<string> errors));
        Assert.Empty(errors);
        RhiPipelineHandle forwardV2 = shaderLibrary.Pipelines.Get(in animatedForward);
        RhiPipelineHandle outlineV2 = shaderLibrary.Pipelines.Get(in animatedOutline);
        RhiPipelineHandle aliasV2 = shaderLibrary.Pipelines.Get(in aliasForward);
        RhiPipelineHandle standardAfterReload = shaderLibrary.Pipelines.Get(in standardForward);
        Assert.NotEqual(forwardV1, forwardV2);
        Assert.NotEqual(outlineV1, outlineV2);
        Assert.NotEqual(aliasV1, aliasV2);
        Assert.Equal(standardV1, standardAfterReload);
        Assert.Contains(forwardV1, device.DestroyedPipelines);
        Assert.Contains(outlineV1, device.DestroyedPipelines);
        Assert.Contains(aliasV1, device.DestroyedPipelines);
        Assert.DoesNotContain(standardV1, device.DestroyedPipelines);

        compiler.FailOnCompilationNumber = compiler.CompilationCount + 3;
        string rejected = replacement + "\n// rejected edit\n";
        Assert.False(shaderLibrary.TryReloadSource(surfacePath, rejected, out errors));
        Assert.NotEmpty(errors);
        Assert.Contains("Simulated shader compile error", errors[0], StringComparison.Ordinal);
        RhiPipelineHandle abandonedPipeline = device.CreatedPipelines[^1];
        Assert.Contains(abandonedPipeline, device.DestroyedPipelines);
        Assert.True(shaderLibrary.InMemorySources.TryReadSource(surfacePath, out string retainedSource));
        Assert.Equal(replacement, retainedSource);
        Assert.Equal(forwardV2, shaderLibrary.Pipelines.Get(in animatedForward));
        Assert.Equal(outlineV2, shaderLibrary.Pipelines.Get(in animatedOutline));
        Assert.Equal(aliasV2, shaderLibrary.Pipelines.Get(in aliasForward));
        Assert.Equal(standardV1, shaderLibrary.Pipelines.Get(in standardForward));
        Assert.DoesNotContain(forwardV2, device.DestroyedPipelines);
        Assert.DoesNotContain(outlineV2, device.DestroyedPipelines);
        Assert.DoesNotContain(aliasV2, device.DestroyedPipelines);
    }

    [Fact]
    public void ShaderLibrary_UpdateShaderGraph_RejectsIncompatibleMaterialLayoutBeforeStaging()
    {
        using var device = new TrackingFakeRhiDevice();
        var compiler = new ToggleableShaderCompiler();
        var shaderLibrary = new ShaderLibrary(device, compiler, includeBuiltInShaders: true, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        const string graphName = "Custom/LayoutGuard";
        ShaderGraphAsset currentAsset = ShaderGraphAsset.Create(
            "game:shader/layout-guard",
            BuildSolidColorGraph(graphName, new Vector3(0.2f, 0.4f, 0.8f)),
            dependencies: [new ShaderGraphDependency("library:existing", "textures/existing.png")]);
        ShaderAsset shader = shaderLibrary.RegisterShaderGraph(currentAsset);
        var material = new MaterialInstance(new MaterialTemplate(shader.Name, shader, ShadingModelId.Pbr));
        var key = new PipelineVariantKey(
            shader.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            RenderStateKey.Create(RhiCullMode.Back, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual),
            material.GetPermutationKey(ShaderPassId.ForwardMain));
        RhiPipelineHandle lastKnownGood = shaderLibrary.Pipelines.Get(in key);
        int compileCountBeforeUpdate = compiler.CompilationCount;
        compiler.ShouldFail = true;

        ShaderGraph incompatibleGraph = BuildTexturedGraph(graphName);
        ShaderGraphAsset incompatibleAsset = ShaderGraphAsset.Create(
            "game:shader/layout-guard",
            incompatibleGraph,
            dependencies: [new ShaderGraphDependency("library:replacement", "textures/detail.png", "Detail")]);
        Assert.False(shaderLibrary.UpdateShaderGraph(incompatibleAsset));
        Assert.Contains("AIBOU_GRAPH_LAYOUT_INCOMPATIBLE", shaderLibrary.Pipelines.LastReloadError, StringComparison.Ordinal);
        Assert.Equal(compileCountBeforeUpdate, compiler.CompilationCount);
        Assert.Same(currentAsset, shader.GraphAsset);
        Assert.Equal("library:existing", shader.GraphAsset!.Dependencies[0].AssetId);
        Assert.Equal(lastKnownGood, shaderLibrary.Pipelines.Get(in key));
        Assert.DoesNotContain(lastKnownGood, device.DestroyedPipelines);

        Assert.False(shaderLibrary.UpdateShaderGraph(incompatibleGraph));
        Assert.Contains("AIBOU_GRAPH_LAYOUT_INCOMPATIBLE", shaderLibrary.Pipelines.LastReloadError, StringComparison.Ordinal);
        Assert.Equal(compileCountBeforeUpdate, compiler.CompilationCount);
        Assert.Same(currentAsset, shader.GraphAsset);
        Assert.Equal(lastKnownGood, shaderLibrary.Pipelines.Get(in key));
        Assert.DoesNotContain(lastKnownGood, device.DestroyedPipelines);
    }

    [Fact]
    public void PackagedShaderLibrary_RejectsRuntimeOnlyGraphRegistrationButAllowsBoundedAssetsAndBuiltIns()
    {
        var capture = ShaderVariantArchive.Capture("hlsl", new ToggleableShaderCompiler());
        _ = capture.Compile(new ShaderCompileRequest(
            "archive-seed",
            "float4 VS() : SV_Position { return 0; }",
            "VS",
            ShaderStage.Vertex));
        ShaderVariantArchive packagedArchive = ShaderVariantArchive.Open("hlsl", capture.ToArray());
        using var device = new TrackingFakeRhiDevice();
        var library = new ShaderLibrary(
            device,
            packagedArchive,
            includeBuiltInShaders: true,
            graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());

        Assert.NotNull(library.FindByName(ShaderLibrary.StandardTemplateName));
        ShaderGraph graph = BuildSolidColorGraph("Custom/PackagedGraph", new Vector3(0.2f, 0.6f, 0.9f));
        ShaderGraphAssetException error = Assert.Throws<ShaderGraphAssetException>(() => library.RegisterShaderGraph(graph));
        Assert.Equal("AIBOU_GRAPH_RUNTIME_ONLY", error.Code);
        Assert.Contains(".aibougraph", error.Message, StringComparison.Ordinal);
        Assert.False(library.SourceProvider.TryReadSource("Hlsl/Generated/Custom_PackagedGraph.surface.hlsl", out _));

        ShaderGraphAsset asset = ShaderGraphAsset.Create("game:shader/packaged-graph", graph);
        ShaderAsset registered = library.RegisterShaderGraph(asset);
        Assert.Same(asset, registered.GraphAsset);
        Assert.True(library.SourceProvider.TryReadSource("Hlsl/Generated/Custom_PackagedGraph.surface.hlsl", out _));
    }

    private static ShaderGraph BuildSolidColorGraph(string name, Vector3 color)
    {
        var g = new ShaderGraphBuilder(name);
        g.Surface(
            albedo: g.Constant(color),
            alpha: g.Constant(1f),
            roughness: g.Constant(0.5f),
            metallic: g.Constant(0f));
        return g.Build();
    }

    private static ShaderGraph BuildTexturedGraph(string name)
    {
        var g = new ShaderGraphBuilder(name);
        Expr<Vector4> detail = g.Sample("Detail", g.Uv0());
        g.Surface(
            albedo: detail.Rgb,
            alpha: detail.A,
            roughness: g.Constant(0.5f),
            metallic: g.Constant(0f));
        return g.Build();
    }

    private static byte[] CreateMinimalBmpRgba(int width, int height, byte r, byte g, byte b, byte a)
    {
        int pixelBytes = width * height * 4;
        int fileSize = 54 + pixelBytes;
        byte[] data = new byte[fileSize];

        // BITMAPFILEHEADER (14 bytes)
        data[0] = (byte)'B';
        data[1] = (byte)'M';
        BitConverter.TryWriteBytes(data.AsSpan(2, 4), fileSize);
        BitConverter.TryWriteBytes(data.AsSpan(10, 4), 54);

        // BITMAPINFOHEADER (40 bytes)
        BitConverter.TryWriteBytes(data.AsSpan(14, 4), 40);
        BitConverter.TryWriteBytes(data.AsSpan(18, 4), width);
        BitConverter.TryWriteBytes(data.AsSpan(22, 4), -height); // top-down
        BitConverter.TryWriteBytes(data.AsSpan(26, 2), (short)1);
        BitConverter.TryWriteBytes(data.AsSpan(28, 2), (short)32);
        BitConverter.TryWriteBytes(data.AsSpan(34, 4), pixelBytes);

        // BGRA pixels
        for (int i = 54; i < fileSize; i += 4)
        {
            data[i] = b;
            data[i + 1] = g;
            data[i + 2] = r;
            data[i + 3] = a;
        }

        return data;
    }

    private sealed class InMemoryProvider : IContentProvider
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public string Name => "InMemoryTest";

        public void Set(string uri, byte[] bytes) => _files[uri.Replace('\\', '/')] = bytes;

        public bool CanHandle(string uri) => _files.ContainsKey(uri.Replace('\\', '/'));

        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            if (!_files.TryGetValue(uri.Replace('\\', '/'), out byte[]? bytes))
            {
                throw new FileNotFoundException(uri);
            }

            return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
        }
    }

    private sealed class ToggleableShaderCompiler : IShaderCompiler
    {
        public bool ShouldFail { get; set; }
        public int? FailOnCompilationNumber { get; set; }
        public int CompilationCount { get; private set; }

        public ShaderCompileResult Compile(ShaderCompileRequest request)
        {
            CompilationCount++;
            if (ShouldFail || CompilationCount == FailOnCompilationNumber)
            {
                throw new InvalidOperationException("Simulated shader compile error");
            }

            return new ShaderCompileResult(Encoding.UTF8.GetBytes(request.Source), request.EntryPoint, FromCache: false);
        }
    }

    private sealed class TrackingFakeRhiDevice : IRhiDevice
    {
        private uint _nextBuffer = 1;
        private uint _nextTexture = 1;
        private uint _nextPipeline = 1;

        public int TexturesCreated { get; private set; }
        public int TexturesDestroyed { get; private set; }
        public List<RhiTextureHandle> DestroyedTextures { get; } = new();
        public List<RhiPipelineHandle> CreatedPipelines { get; } = new();
        public List<RhiPipelineHandle> DestroyedPipelines { get; } = new();

        public string BackendName => "Fake";
        public RhiDeviceCapabilities Capabilities { get; } = new(
            "Fake", 0, true, 6, 6, 3, 0, 0, true, false);
        public int PendingDeferredReleases => 0;
        public int FrameLatency => 2;
        public ulong CurrentFrameIndex => 0;
        public bool HasSwapChain => false;
        public RhiFormat BackBufferFormat => RhiFormat.R8G8B8A8_UNorm;
        public double LastGpuFrameTimeMs => 0.0;
        public double LastFrameFenceWaitMs => 0.0;
        public ulong LastFrameUploadBytes => 0;
        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => ReadOnlySpan<GpuPassTiming>.Empty;

        public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc) => new(_nextBuffer++);
        public void DestroyBuffer(RhiBufferHandle handle) { }
        public void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged { }

        public RhiTextureHandle CreateTexture(in RhiTextureDesc desc)
        {
            TexturesCreated++;
            return new RhiTextureHandle(_nextTexture++);
        }

        public void DestroyTexture(RhiTextureHandle handle)
        {
            TexturesDestroyed++;
            DestroyedTextures.Add(handle);
        }

        public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) { }
        public void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) { }

        public RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc)
        {
            var handle = new RhiPipelineHandle(_nextPipeline++);
            CreatedPipelines.Add(handle);
            return handle;
        }

        public RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc)
        {
            var handle = new RhiPipelineHandle(_nextPipeline++);
            CreatedPipelines.Add(handle);
            return handle;
        }

        public void DestroyPipeline(RhiPipelineHandle handle) => DestroyedPipelines.Add(handle);

        public BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle) => new(0);
        public void BeginFrame() { }
        public void EndFrame() { }
        public void ConfigureSwapChain(nint windowHandle, uint width, uint height) { }
        public IRhiCommandList AcquireCommandList(RhiQueueType queue = RhiQueueType.Graphics) => throw new NotSupportedException();
        public void Submit(IRhiCommandList commandList) { }
        public void Present(bool vsync = true) { }
        public void ResizeSwapChain(uint width, uint height) { }
        public void WaitIdle() { }
        public RhiTextureHandle GetBackBufferTexture() => new(1);
        public bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public void Dispose() { }
    }
}
