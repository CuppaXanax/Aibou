using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Materials;
using Aibou.Content.Serialization;
using Aibou.Core.Reload;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Sprites;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Materials;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class MaterialShaderTests
{
    [Fact]
    public void ShaderPassSource_ResolvesLogicalPathsAndUsesRequiredFeaturesForLanguageAvailability()
    {
        var standard = new ShaderPassSource { LogicalPath = "Passes/ForwardMain" };
        Assert.Equal("Hlsl/Passes/ForwardMain.hlsl", standard.ResolvePath(RHIShaderTarget.Hlsl6_6));
        Assert.Equal("Wgsl/Passes/ForwardMain.wgsl", standard.ResolvePath(RHIShaderTarget.Wgsl));
        Assert.True(standard.Supports(RHIShaderTarget.Hlsl6_6));
        Assert.True(standard.Supports(RHIShaderTarget.Wgsl));

        var meshlet = new ShaderPassSource
        {
            LogicalPath = "Passes/MeshletForward",
            RequiredFeatures = ShaderFeature.MeshShaders
        };
        Assert.True(meshlet.Supports(RHIShaderTarget.Hlsl6_6));
        Assert.False(meshlet.Supports(new RHIShaderTarget(RHIShaderLanguage.Hlsl, "6_4")));
        Assert.False(meshlet.Supports(RHIShaderTarget.Wgsl));
        Assert.Throws<NotSupportedException>(() => meshlet.ResolvePath(RHIShaderTarget.Wgsl));
        Assert.Throws<ArgumentException>(() =>
            new ShaderPassSource { LogicalPath = "Passes/ForwardMain.hlsl" }.ResolvePath(RHIShaderTarget.Hlsl6_6));
    }

    [Fact]
    public void MaterialPass_RejectsMissingDeviceFeatureBeforeReadingSources()
    {
        using var device = new CountingFakeRHIDevice();
        var library = new ShaderLibrary(device, new FakeShaderCompiler(), graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        ShaderAsset asset = library.FindByName(ShaderLibrary.StandardTemplateName)!;
        asset.AssignPass(ShaderPassId.ForwardMain, new ShaderPassSource
        {
            LogicalPath = "Passes/NeedsWaves",
            RequiredFeatures = ShaderFeature.WaveOperations
        });
        var key = new ShaderVariantKey(asset.Id, ShaderPassId.ForwardMain, ShaderStage.Vertex, default);
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => library.VariantCache.GetOrCompile(key));
        Assert.Contains(nameof(ShaderFeature.WaveOperations), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ShaderArchive_ReplaysFlattenedWgslWithoutSourceOrFallback()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        var capture = ShaderVariantArchive.Capture("wgsl", new PrecompiledWgslShaderCompiler());
        var source = new ShaderLibrary(device, capture, graphEmitter: new WgslGraphEmitter());
        var asset = source.FindByName(ShaderLibrary.StandardTemplateName)!;
        var key = new ShaderVariantKey(asset.Id, ShaderPassId.ForwardMain, ShaderStage.Vertex, default);
        byte[] compiled = source.VariantCache.GetOrCompile(key);
        byte[] data = capture.ToArray();
        var packaged = ShaderVariantArchive.Open("wgsl", data);
        var replay = new ShaderLibrary(device, packaged, graphEmitter: new WgslGraphEmitter());
        Assert.True(replay.SourceProvider.Remove(replay.BuiltInSources!));
        Assert.Equal(compiled, replay.VariantCache.GetOrCompile(key));
        Assert.Throws<InvalidOperationException>(() => replay.VariantCache.GetOrCompile(
            new ShaderVariantKey(asset.Id, key.Pass, ShaderStage.Pixel, default)));
        Assert.Throws<InvalidDataException>(() => ShaderVariantArchive.Open("dxil", data));
        data[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => ShaderVariantArchive.Open("wgsl", data));
    }

    [Fact]
    public void ShaderArchive_IsCanonicalAndSharesIdenticalStageModules()
    {
        var vertex = new ShaderCompileRequest("UI", UiOverlayShaders.Requests(RHIShaderTarget.Wgsl)[0].Source, "UiVS", ShaderStage.Vertex,
            new Dictionary<string, string> { ["B"] = "2", ["A"] = "1" });
        var pixel = vertex with { Stage = ShaderStage.Pixel, EntryPoint = "UiPS" };
        var first = ShaderVariantArchive.Capture("wgsl", new PrecompiledWgslShaderCompiler());
        first.Compile(vertex);
        first.Compile(pixel);
        var second = ShaderVariantArchive.Capture("wgsl", new PrecompiledWgslShaderCompiler());
        second.Compile(pixel);
        second.Compile(vertex with { Defines = new Dictionary<string, string> { ["A"] = "1", ["B"] = "2" } });
        Assert.Equal(first.ToArray(), second.ToArray());
        var replay = ShaderVariantArchive.Open("wgsl", first.ToArray());
        Assert.Same(replay.Compile(vertex).Bytecode, replay.Compile(pixel).Bytecode);
        Assert.Throws<InvalidOperationException>(() => replay.Compile(vertex with { Source = vertex.Source + "\n" }));
    }


    [Fact]
    public void MaterialParameters_AreCaseInsensitiveAndDefaultToInvalidTexture()
    {
        var material = new AibouMaterial();
        material.SetScalar("customGlow", 2.5f);
        material.SetVector("customTint", new Vector4(1f, 2f, 3f, 4f));
        material.SetTexture("customMap", new AssetHandle<AibouTexture>(42));

        Assert.Equal(2.5f, material.GetScalar("CUSTOMGLOW"));
        Assert.Equal(0.7f, material.GetScalar("absent", 0.7f));
        Assert.Equal(new Vector4(1f, 2f, 3f, 4f), material.GetVector("CUSTOMTINT"));
        Assert.Equal(Vector4.One, material.GetVector("absent", Vector4.One));
        Assert.Equal(42u, material.GetTexture("CUSTOMMAP").Id);
        Assert.False(material.GetTexture("absent").IsValid);
    }

    [Fact]
    public void MaterialShaderMapping_DerivesTextureFeaturesFromDeclaredAssetSlots()
    {
        MaterialAssetDto dto = new()
        {
            Textures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.Normal] = "normal.png",
                [MaterialParameterNames.MetalRough] = "metal-rough.png",
                [MaterialParameterNames.Emissive] = "emissive.png",
                [MaterialParameterNames.BaseColor] = "base-color.png",
                ["customMap"] = "custom.png"
            }
        };

        Assert.Equal(
            ShaderFeatureFlags.NormalMap | ShaderFeatureFlags.MetalRoughTex | ShaderFeatureFlags.Emissive,
            MaterialShaderMapping.GetDeclaredTextureFeatures(dto));
    }

    [Fact]
    public void BinaryMaterial_RoundTripsNamedParametersAndStableSurfaceIdentity()
    {
        Guid contractId = Guid.Parse("7a1bde49-1a9c-4f78-9b11-1196772532b7");
        Guid surfaceId = Guid.Parse("aa8a5039-8f04-4e77-9c2c-b3142ac88d78");
        var material = new AibouMaterial
        {
            Name = "Named",
            ShadingModel = MaterialShadingModel.Custom,
            ShaderSurfaceContractId = contractId,
            ShaderSurfaceId = surfaceId,
            BlendMode = MaterialBlendMode.AlphaBlend,
            CullMode = MaterialCullMode.None,
            DoubleSided = true,
            AlphaCutoff = 0.4f,
            FeatureOverrides = ["NormalMap"]
        };
        material.SetScalar("CUSTOM", 3.5f);
        material.SetVector("TINT", new Vector4(0.2f, 0.4f, 0.6f, 1f));
        material.SetTexture("MASK", new AssetHandle<AibouTexture>(17));

        using var stream = new MemoryStream();
        AibouBinaryCodec.WriteMaterial(stream, material);
        stream.Position = 0;
        var copy = AibouBinaryCodec.ReadMaterial(stream);

        Assert.Equal((ushort)2, AibouBinaryCodec.CurrentSchemaVersion);
        stream.Position = 0;
        using (var headerReader = new BinaryReader(new MemoryStream(stream.ToArray())))
        {
            _ = headerReader.ReadUInt32();
            Assert.Equal((ushort)4, headerReader.ReadUInt16());
        }
        Assert.Equal(material.Name, copy.Name);
        Assert.Equal(material.ShadingModel, copy.ShadingModel);
        Assert.Equal(material.ShaderTemplate, copy.ShaderTemplate);
        Assert.Equal(contractId, copy.ShaderSurfaceContractId);
        Assert.Equal(surfaceId, copy.ShaderSurfaceId);
        Assert.Equal(material.BlendMode, copy.BlendMode);
        Assert.Equal(material.CullMode, copy.CullMode);
        Assert.Equal(material.DoubleSided, copy.DoubleSided);
        Assert.Equal(material.AlphaCutoff, copy.AlphaCutoff);
        Assert.Equal(material.FeatureOverrides, copy.FeatureOverrides);
        Assert.Equal(3.5f, copy.GetScalar("custom"));
        Assert.Equal(new Vector4(0.2f, 0.4f, 0.6f, 1f), copy.GetVector("tint"));
        Assert.Equal(17u, copy.GetTexture("mask").Id);
    }

    [Theory]
    [InlineData((ushort)1)]
    [InlineData((ushort)2)]
    [InlineData((ushort)3)]
    public void BinaryMaterial_ReadsPreviousSchemasWithoutSurfaceIdentity(ushort version)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0x55424941u);
            writer.Write(version);
            writer.Write((byte)3);
            writer.Write("Legacy");
            writer.Write((int)MaterialShadingModel.PbrMetallicRoughness);
            writer.Write(false);
            if (version >= 3)
            {
                writer.Write(false);
            }
            writer.Write((int)MaterialBlendMode.Opaque);
            writer.Write(false);
            writer.Write(false);
            writer.Write(0f);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
        }

        stream.Position = 0;
        AibouMaterial legacy = AibouBinaryCodec.ReadMaterial(stream);

        Assert.Equal("Legacy", legacy.Name);
        Assert.Null(legacy.ShaderSurfaceContractId);
        Assert.Null(legacy.ShaderSurfaceId);
        Assert.Equal(1, legacy.ShaderSurfaceLayoutVersion);
    }

    [Fact]
    public void MaterialJson_ResolvesStableSurfaceIdentityAndRejectsAmbiguousReferences()
    {
        const string contractId = "7a1bde49-1a9c-4f78-9b11-1196772532b7";
        const string surfaceId = "aa8a5039-8f04-4e77-9c2c-b3142ac88d78";
        const string json = """
        { "version": 1, "surface": { "contractId": "7a1bde49-1a9c-4f78-9b11-1196772532b7",
          "surfaceId": "aa8a5039-8f04-4e77-9c2c-b3142ac88d78" } }
        """;
        MaterialAssetDto dto = JsonSerializer.Deserialize(json, MaterialJsonContext.Default.MaterialAssetDto)!;
        MaterialAssetValidator.Validate(dto);
        AibouMaterial material = MaterialAssetValidator.ToMaterial(dto, "Paint");

        Assert.Equal(Guid.Parse(contractId), material.ShaderSurfaceContractId);
        Assert.Equal(Guid.Parse(surfaceId), material.ShaderSurfaceId);
        Assert.Null(material.ShaderTemplate);
        Assert.Throws<InvalidDataException>(() =>
            MaterialAssetValidator.Validate(JsonSerializer.Deserialize(
                """{ "version": 1, "template": "Aibou/Standard", "surface": { "contractId": "7a1bde49-1a9c-4f78-9b11-1196772532b7", "surfaceId": "aa8a5039-8f04-4e77-9c2c-b3142ac88d78" } }""",
                MaterialJsonContext.Default.MaterialAssetDto)!));
        Assert.Throws<InvalidDataException>(() =>
            MaterialAssetValidator.Validate(JsonSerializer.Deserialize(
                """{ "version": 1, "surface": { "contractId": "bad", "surfaceId": "aa8a5039-8f04-4e77-9c2c-b3142ac88d78" } }""",
                MaterialJsonContext.Default.MaterialAssetDto)!));
    }

    [Fact]
    public void MaterialJson_LoadsAdditionalNamedParameters()
    {
        const string json = """
        { "version": 1, "template": "Aibou/Standard",
          "scalars": { "extraGlow": 2.5 },
          "vectors": { "extraTint": [0.2, 0.3, 0.4, 1.0] },
          "textures": { "extraMap": "maps/extra.png" } }
        """;
        var dto = JsonSerializer.Deserialize(json, MaterialJsonContext.Default.MaterialAssetDto)!;
        MaterialAssetValidator.Validate(dto);
        var material = MaterialAssetValidator.ToMaterial(dto, "Named");

        Assert.Equal(2.5f, material.GetScalar("EXTRAGLOW"));
        Assert.Equal(new Vector4(0.2f, 0.3f, 0.4f, 1f), material.GetVector("EXTRATINT"));
        Assert.Equal("maps/extra.png", dto.Textures!["extraMap"]);
        dto.Vectors!["bad"] = [0f, 1f];
        Assert.Throws<InvalidDataException>(() => MaterialAssetValidator.Validate(dto));
    }

    [Theory]
    [InlineData(RetroTexturePolicy.Rgb555Dithered)]
    [InlineData(RetroTexturePolicy.Rgb555Stp1BitAlpha)]
    public void MaterialTexture_UploadsSevenQuantizedMips(RetroTexturePolicy policy)
    {
        using var device = new CountingFakeRHIDevice();
        using var content = new ContentManager(new ContentSystemOptions { RetroTexturePolicy = policy }, new MemoryBudgetTracker());
        var pixels = new byte[64 * 64 * 4];
        for (int p = 0; p < pixels.Length; p += 4)
        {
            pixels[p] = (byte)(p / 4 % 251);
            pixels[p + 1] = (byte)(p / 8 % 249);
            pixels[p + 2] = 123;
            pixels[p + 3] = 96;
        }
        var texture = content.RegisterTexture(new AibouTexture { Width = 64, Height = 64, RgbaPixels = pixels });
        using var renderer = new RendererSubsystem(new RendererOptions { UseDefault3DPasses = false }, device, content: content);
        Assert.True(renderer.GetOrUploadTexture(texture, generateMips: true).IsValid);
        Assert.Equal(7u, device.LastTextureDesc.MipLevels);
        Assert.Equal(7, device.UploadedMips.Count);
        for (int mip = 0; mip < 7; mip++)
        {
            var (width, height, bytes) = device.UploadedMips[mip];
            Assert.Equal(64u >> mip, width);
            Assert.Equal(width, height);
            Assert.Equal(width * height * 4, (uint)bytes.Length);
            for (int p = 0; p < bytes.Length; p += 4)
            {
                for (int c = 0; c < 3; c++)
                {
                    Assert.Contains(bytes[p + c], Enumerable.Range(0, 32).Select(x => (byte)((x * 255 + 15) / 31)));
                }

                if (policy == RetroTexturePolicy.Rgb555Stp1BitAlpha)
                {
                    Assert.Contains(bytes[p + 3], new byte[] { 0, 255 });
                }
            }
        }
    }

    [Theory]
    [InlineData(RetroTexturePolicy.Rgb555NoMips)]
    [InlineData(RetroTexturePolicy.Rgb555Stp1BitAlphaNoMips)]
    public void Ps1Texture_AndSpriteAtlas_UploadOnlyBaseLevel(RetroTexturePolicy policy)
    {
        using var device = new CountingFakeRHIDevice();
        using var content = new ContentManager(new ContentSystemOptions { RetroTexturePolicy = policy }, new MemoryBudgetTracker());
        var texture = new AibouTexture { Width = 4, Height = 4, RgbaPixels = Enumerable.Repeat((byte)167, 64).ToArray() };
        var handle = content.RegisterTexture(texture);
        Assert.False(texture.GenerateMips);
        using var renderer = new RendererSubsystem(new RendererOptions { UseDefault3DPasses = false }, device, content: content);
        Assert.True(renderer.GetOrUploadTexture(handle, generateMips: true).IsValid);
        Assert.Equal(1u, device.LastTextureDesc.MipLevels);
        Assert.Single(device.UploadedMips);
    }

    [Fact]
    public void SpriteAtlas_DefaultsToOneMip_AndColorMipsAverageInLinearSpace()
    {
        using var device = new CountingFakeRHIDevice();
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        var texture = content.RegisterTexture(new AibouTexture
        {
            Width = 2,
            Height = 2,
            RgbaPixels = [0, 0, 0, 255, 255, 255, 255, 255, 0, 0, 0, 255, 255, 255, 255, 255]
        });
        using var renderer = new RendererSubsystem(new RendererOptions { UseDefault3DPasses = false }, device, content: content);
        Assert.True(renderer.GetOrUploadTexture(texture).IsValid);
        Assert.Equal(1u, device.LastTextureDesc.MipLevels);
        Assert.Single(device.UploadedMips);

        device.UploadedMips.Clear();
        Assert.True(renderer.GetOrUploadTexture(texture, generateMips: true).IsValid);
        Assert.Equal(2u, device.LastTextureDesc.MipLevels);
        Assert.InRange(device.UploadedMips[1].Pixels[0], (byte)186, (byte)190);
    }

    [Fact]
    public void LinearDataMips_AverageRawChannels_AndAlphaCoverageSurvivesReduction()
    {
        using var device = new CountingFakeRHIDevice();
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        byte[] pixels = new byte[8 * 8 * 4];
        for (int i = 0; i < 64; i++)
        {
            pixels[i * 4] = i % 2 == 0 ? (byte)0 : (byte)255;
            pixels[i * 4 + 3] = i is 0 or 2 ? (byte)255 : (byte)0;
        }
        var texture = content.RegisterTexture(new AibouTexture
        {
            Width = 8,
            Height = 8,
            RgbaPixels = pixels,
            IsSrgb = false
        });
        using var renderer = new RendererSubsystem(new RendererOptions { UseDefault3DPasses = false }, device, content: content);
        Assert.True(renderer.GetOrUploadTexture(texture, generateMips: true).IsValid);
        Assert.Equal((byte)128, device.UploadedMips[1].Pixels[0]);
        Assert.Contains(Enumerable.Range(0, device.UploadedMips[1].Pixels.Length / 4),
            i => device.UploadedMips[1].Pixels[i * 4 + 3] >= 128);
    }

    [Fact]
    public void HairStencil_PreservesDoubleSidedPresetAndMaterialOpacity()
    {
        using var device = new CountingFakeRHIDevice();
        var lib = new ShaderLibrary(device, new FakeShaderCompiler(), graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var mat = new MaterialInstance(new MaterialTemplate("hair", lib.FindByName(ShaderLibrary.MToonTemplateName)!, ShadingModelId.MToon),
            renderState: RenderStateKey.Create(RHICullMode.None, RHIBlendMode.AlphaBlend,
                RHIDepthMode.ReadWriteLessEqual, colorWrite: false));
        mat.Params.BaseColor.W = 0.75f;
        mat.ConfigureHairMask();
        Assert.Equal(RHICullMode.None, mat.RenderState.CullMode);
        Assert.Equal(RHIBlendMode.AlphaBlend, mat.RenderState.BlendMode);
        Assert.False(mat.RenderState.ColorWriteEnabled);
        Assert.Equal((byte)0x80, mat.RenderState.ToStencilDesc().WriteMask);
        Assert.Equal((byte)0x80, mat.StencilRef);
        mat.ConfigureEyesThroughHair(throughHairAlpha: 0.35f);
        Assert.Equal(RHICullMode.None, mat.RenderState.CullMode);
        Assert.Equal(RHIBlendMode.AlphaBlend, mat.RenderState.BlendMode);
        Assert.Equal((byte)0x80, mat.RenderState.ToStencilDesc().ReadMask);
        Assert.Equal(0.75f, mat.Params.BaseColor.W);
        Assert.Equal(0.35f, mat.ThroughHairAlpha);
        Assert.NotEqual(0u, mat.DrawFlags & (uint)MaterialDrawFlags.EyesThroughHairOverlay);
        Assert.Equal(0.15f, mat.MaxHairShadowDistance);
    }

    internal sealed class CountingFakeRHIDevice : IRHIDevice
    {
        private uint _nextPipeline = 1;
        public RHITextureDesc LastTextureDesc { get; private set; }
        public List<(uint Width, uint Height, byte[] Pixels)> UploadedMips { get; } = [];
        public int GraphicsPipelineCreateCount { get; private set; }
        public int PipelineDestroyCount { get; private set; }
        public string BackendName => "Fake";
        public RHIDeviceCapabilities Capabilities { get; } = new(
            "Fake", 0, true, 6, 6, 3, 0, 0, true, false) { ShaderTarget = RHIShaderTarget.Hlsl6_6 };
        public int PendingDeferredReleases => 0;
        public int FrameLatency => 2;
        public ulong CurrentFrameIndex => 0;
        public bool HasSwapChain => false;
        public RHIFormat BackBufferFormat => RHIFormat.R8G8B8A8_UNorm;
        public double LastGpuFrameTimeMs => 0.0;
        public double LastFrameFenceWaitMs => 0.0;
        public ulong LastFrameUploadBytes => 0;
        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => ReadOnlySpan<GpuPassTiming>.Empty;

        public RHIBufferHandle CreateBuffer(in RHIBufferDesc desc) => new(1);
        public void DestroyBuffer(RHIBufferHandle handle) { }
        public void UploadBufferData<T>(RHIBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged { }
        public RHITextureHandle CreateTexture(in RHITextureDesc desc)
        {
            LastTextureDesc = desc;
            return new(1);
        }
        public void DestroyTexture(RHITextureHandle handle) { }
        public void UploadTexture2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) { }
        public void UploadTextureMip(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel)
        {
            Assert.Equal((uint)UploadedMips.Count, mipLevel);
            UploadedMips.Add((width, height, rgbaPixels.ToArray()));
        }
        public RHIPipelineHandle CreateGraphicsPipeline(RHIGraphicsPipelineDesc desc)
        {
            GraphicsPipelineCreateCount++;
            return new RHIPipelineHandle(_nextPipeline++);
        }
        public RHIPipelineHandle CreateComputePipeline(RHIComputePipelineDesc desc) => new(_nextPipeline++);
        public void DestroyPipeline(RHIPipelineHandle handle) => PipelineDestroyCount++;
        public BindlessDescriptorIndex GetBindlessIndex(RHIBufferHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessIndex(RHITextureHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessUavIndex(RHITextureHandle handle) => new(0);
        public void BeginFrame() { }
        public void EndFrame() { }
        public void ConfigureSwapChain(nint windowHandle, uint width, uint height) { }
        public IRHICommandList AcquireCommandList(RHIQueueType queue = RHIQueueType.Graphics) => throw new NotSupportedException();
        public void Submit(IRHICommandList commandList) { }
        public void Present(bool vsync = true) { }
        public void ResizeSwapChain(uint width, uint height) { }
        public void WaitIdle() { }
        public RHITextureHandle GetBackBufferTexture() => new(1);
        public bool TryReadbackTexture2D(RHITextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public void Dispose() { }
    }

    internal sealed class FakeShaderCompiler : IShaderCompiler
    {
        public bool FailNext { get; set; }
        public int CompileCount { get; private set; }

        public ShaderCompileResult Compile(ShaderCompileRequest request)
        {
            CompileCount++;
            if (FailNext)
            {
                throw new InvalidOperationException("Simulated shader compile failure.");
            }
            return new ShaderCompileResult([0x44, 0x58, 0x42, 0x43], string.Empty, false);
        }
    }

    [Fact]
    public void PermutationKey_NormalizesUnsupportedAndPassIrrelevantFeatures()
    {
        var requested = ShaderFeatureFlags.Skinned | ShaderFeatureFlags.NormalMap | ShaderFeatureFlags.Emissive | ShaderFeatureFlags.AlphaTest;
        var supported = ShaderFeatureFlags.Skinned | ShaderFeatureFlags.AlphaTest | ShaderFeatureFlags.Emissive;

        // ShadowCaster strips NormalMap and Emissive, keeps Skinned and AlphaTest, and forces ShadingModel = Pbr.
        var shadowKey = ShaderPermutationKey.Normalize(requested, ShadingModelId.MToon, supported, ShaderPassId.ShadowCaster);
        Assert.Equal(ShaderFeatureFlags.Skinned | ShaderFeatureFlags.AlphaTest, shadowKey.FeatureFlags);
        Assert.Equal((byte)ShadingModelId.Pbr, shadowKey.ShadingModel);

        // ForwardMain strips unsupported NormalMap, keeps Skinned | Emissive | AlphaTest and MToon.
        var forwardKey = ShaderPermutationKey.Normalize(requested, ShadingModelId.MToon, supported, ShaderPassId.ForwardMain);
        Assert.Equal(ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Emissive | ShaderFeatureFlags.AlphaTest, forwardKey.FeatureFlags);
        Assert.Equal((byte)ShadingModelId.MToon, forwardKey.ShadingModel);

        var outlineKey = ShaderPermutationKey.Normalize(
            ShaderFeatureFlags.Skinned | ShaderFeatureFlags.AlphaTest,
            ShadingModelId.MToon, supported, ShaderPassId.Outline);
        Assert.True((outlineKey.FeatureFlags & ShaderFeatureFlags.AlphaTest) != 0);
    }

    [Fact]
    public void PipelineVariantKey_EqualityAndHash_NoBoxing()
    {
        var state = RenderStateKey.Create(RHICullMode.Back, RHIBlendMode.Opaque, RHIDepthMode.ReadWriteLessEqual);
        var perm = new ShaderPermutationKey(ShaderFeatureFlags.Skinned | ShaderFeatureFlags.AlphaTest, ShadingModelId.Pbr);
        var keyA = new PipelineVariantKey(1, ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain, state, perm);
        var keyB = new PipelineVariantKey(1, ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain, state, perm);
        var keyC = new PipelineVariantKey(1, ShaderPassId.Transparent, PipelineVariantCache.TargetLayoutTransparent, state, perm);

        Assert.Equal(keyA, keyB);
        Assert.Equal(keyA.GetHashCode(), keyB.GetHashCode());
        Assert.NotEqual(keyA, keyC);

        var dict = new Dictionary<PipelineVariantKey, int> { [keyA] = 42 };
        AllocationGate.AssertZeroAllocation(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                if (!dict.TryGetValue(keyB, out int v) || v != 42)
                {
                    throw new InvalidOperationException();
                }
            }
        });
    }

    [Fact]
    public void ShaderPreprocessor_ResolvesIncludesConditionalsAndPragmaOnce()
    {
        var sources = new InMemoryShaderSourceProvider();
        sources.SetSource("Common/Header.hlsl", """
            #pragma once
            static const float kAnswer = 42.0;
            """);
        sources.SetSource("Main.hlsl", """
            #include "Common/Header.hlsl"
            #include "Common/Header.hlsl"
            #ifdef AIBOU_FEAT_SKINNED
            float GetVal() { return kAnswer; }
            #else
            float GetVal() { return 0.0; }
            #endif
            """);

        var pp = new ShaderPreprocessor(sources);
        string withSkin = pp.Preprocess("Main.hlsl", new HashSet<string>(StringComparer.Ordinal) { "AIBOU_FEAT_SKINNED" });
        string withoutSkin = pp.Preprocess("Main.hlsl", new HashSet<string>(StringComparer.Ordinal));

        Assert.Equal(1, CountOccurrences(withSkin, "kAnswer = 42.0"));
        Assert.Contains("return kAnswer;", withSkin);
        Assert.DoesNotContain("return 0.0;", withSkin);
        Assert.Contains("return 0.0;", withoutSkin);
        Assert.DoesNotContain("return kAnswer;", withoutSkin);
    }

    [Fact]
    public void ShaderPreprocessor_DetectsIncludeCycle()
    {
        var sources = new InMemoryShaderSourceProvider();
        sources.SetSource("A.hlsl", "#include \"B.hlsl\"\n");
        sources.SetSource("B.hlsl", "#include \"A.hlsl\"\n");

        var pp = new ShaderPreprocessor(sources);
        Assert.Throws<InvalidOperationException>(() => pp.Preprocess("A.hlsl", new HashSet<string>()));
    }

    [Fact]
    public void ShaderPreprocessor_IncludeEditChangesFlattenedHash()
    {
        var sources = new InMemoryShaderSourceProvider();
        sources.SetSource("Inc.hlsl", "static const float kV = 1.0;");
        sources.SetSource("Root.hlsl", "#include \"Inc.hlsl\"\nfloat F() { return kV; }");

        var pp = new ShaderPreprocessor(sources);
        string flat1 = pp.Preprocess("Root.hlsl", new HashSet<string>());
        byte[] hash1 = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(flat1));

        sources.SetSource("Inc.hlsl", "static const float kV = 2.0;");
        string flat2 = pp.Preprocess("Root.hlsl", new HashSet<string>());
        byte[] hash2 = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(flat2));

        Assert.NotEqual(Convert.ToHexString(hash1), Convert.ToHexString(hash2));
    }

    [Fact]
    public void MaterialJson_RoundTrip_SourceGen()
    {
        const string json = """
        {
          "version": 1,
          "name": "Hero_Jacket",
          "template": "Aibou/MToon",
          "blend": "Opaque",
          "cull": "None",
          "alphaCutoff": 0.35,
          "features": ["Emissive", "NormalMap"],
          "params": {
            "baseColor": [0.8, 0.2, 0.3, 1.0],
            "shadeColor": [0.4, 0.1, 0.15, 1.0],
            "emissive": [0.1, 0.5, 0.9],
            "emissiveStrength": 2.5,
            "roughness": 0.45,
            "metallic": 0.15,
            "normalScale": 1.25,
            "occlusionStrength": 0.9
          },
          "custom": { "rimWidth": 0.4, "rimPower": 3.0 },
          "textures": {
            "baseColor": "tex/jacket.png",
            "normal": "tex/jacket_n.png"
          }
        }
        """;

        MaterialAssetDto? dto = JsonSerializer.Deserialize(json, MaterialJsonContext.Default.MaterialAssetDto);
        Assert.NotNull(dto);
        MaterialAssetValidator.Validate(dto!, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Aibou/MToon" });

        Assert.Equal("Hero_Jacket", dto!.Name);
        Assert.Equal("Aibou/MToon", dto.Template);
        Assert.Equal(MaterialBlendMode.Opaque, dto.Blend);
        Assert.Equal(MaterialCullMode.None, dto.Cull);
        Assert.Equal(0.35f, dto.AlphaCutoff);
        Assert.Equal(2.5f, dto.Params!.EmissiveStrength);
        Assert.Equal(0.4f, dto.Custom!["rimWidth"]);

        string roundTripped = JsonSerializer.Serialize(dto, MaterialJsonContext.Default.MaterialAssetDto);
        MaterialAssetDto? dto2 = JsonSerializer.Deserialize(roundTripped, MaterialJsonContext.Default.MaterialAssetDto);
        Assert.NotNull(dto2);
        Assert.Equal(dto.Name, dto2!.Name);
        Assert.Equal(dto.Blend, dto2.Blend);
        Assert.Equal(dto.AlphaCutoff, dto2.AlphaCutoff);
    }

    [Fact]
    public void MaterialJson_RejectsUnknownTemplate()
    {
        const string json = """{ "version": 1, "name": "Bad", "template": "Unknown/Shader" }""";
        var dto = JsonSerializer.Deserialize(json, MaterialJsonContext.Default.MaterialAssetDto)!;
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Aibou/Standard", "Aibou/MToon", "Aibou/Unlit" };
        Assert.Throws<InvalidDataException>(() => MaterialAssetValidator.Validate(dto, known));
    }

    [Fact]
    public void MaterialJson_RejectsUnknownFeature()
    {
        const string json = """{ "version": 1, "name": "BadFeat", "template": "Aibou/Standard", "features": ["NotARealFeature"] }""";
        var dto = JsonSerializer.Deserialize(json, MaterialJsonContext.Default.MaterialAssetDto)!;
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Aibou/Standard" };
        Assert.Throws<InvalidDataException>(() => MaterialAssetValidator.Validate(dto, known));
    }

    [Fact]
    public void MaterialGpuParams_SizeIs128_RootBlockIs160()
    {
        Assert.Equal(128, Unsafe.SizeOf<MaterialGpuParams>());
        Assert.Equal(32, Unsafe.SizeOf<DrawGpuParams>());
        Assert.Equal(160, Unsafe.SizeOf<DrawConstantBlock>());
        Assert.Equal(64, Unsafe.SizeOf<MaterialCustomArray>());
    }

    [Fact]
    public void EightMaterialTexturesAndStencilFlags_AreAvailableWithoutChangingDefaults()
    {
        using var device = new CountingFakeRHIDevice();
        var lib = new ShaderLibrary(device, new FakeShaderCompiler(), graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var mat = new MaterialInstance(new MaterialTemplate("test", lib.FindByName(ShaderLibrary.MToonTemplateName)!, ShadingModelId.MToon));
        Assert.True(mat.ReceiveSsao);
        Assert.Equal(0u, mat.DrawFlags);
        Assert.Equal(0.0f, MaterialGpuParams.CreateDefault().Npr.W);
        Assert.Equal(0.025f, mat.DepthRimWidth);
        Assert.Equal(0.03f, mat.DepthRimThreshold);
        mat.DepthRimWidth = 0.06f;
        mat.DepthRimThreshold = 0.08f;
        Assert.Equal(0.06f, mat.DepthRimWidth);
        Assert.Equal(0.08f, mat.DepthRimThreshold);
        Assert.Equal(0f, mat.Params.ShadeColor.W);
        Assert.Equal(0f, mat.Params.RimColor.W);
        mat.DepthRimWidth = 0f;
        mat.DepthRimThreshold = 0f;
        Assert.Equal(0f, mat.DepthRimWidth);
        Assert.Equal(0f, mat.DepthRimThreshold);
        mat.OutlineWidth = 0.02f;
        Assert.Equal(0.02f, mat.Params.Npr.W);

        for (int i = 0; i < 8; i++)
        {
            mat.SetTexture((MaterialTextureSlot)i, new RHITextureHandle((uint)i + 1), (uint)i + 10);
        }

        Assert.Equal(14u, mat.Params.RampTex);
        Assert.Equal(15u, mat.Params.IlmTex);
        Assert.Equal(16u, mat.Params.SdfFaceTex);
        Assert.Equal(17u, mat.Params.CustomTex0);
        Assert.Equal(new RHITextureHandle(8), mat.Custom0Texture);

        mat.ReceiveSsao = false;
        mat.HairAnisotropicHighlight = true;
        mat.CrispRim = true;
        mat.StencilRef = 7;
        Assert.Equal((uint)(MaterialDrawFlags.DisableSsao |
            MaterialDrawFlags.HairAnisotropicHighlight | MaterialDrawFlags.CrispRim), mat.DrawFlags);
        Assert.Equal((byte)7, mat.StencilRef);

        mat.IlmChannelLayout = IlmChannelLayout.GuiltyGear;
        mat.ThresholdShadows = true;
        mat.ToonLocalLights = true;
        mat.FlatAmbient = true;
        mat.DisableScreenSpaceOutline = true;
        Assert.Equal(IlmChannelLayout.GuiltyGear, mat.IlmChannelLayout);
        Assert.Equal(1u << 8, (uint)MaterialDrawFlags.IlmLayoutMask & mat.DrawFlags);
        Assert.True(mat.ThresholdShadows && mat.ToonLocalLights && mat.FlatAmbient
            && mat.DisableScreenSpaceOutline);
        mat.IlmChannelLayout = IlmChannelLayout.Genshin;
        Assert.Equal(0u, (uint)MaterialDrawFlags.IlmLayoutMask & mat.DrawFlags);

        RenderStateKey write = RenderStateKey.CreateStencilWrite(0x0F);
        RenderStateKey test = RenderStateKey.CreateStencilTest(RHICompareFunc.NotEqual, 0x0F);
        Assert.Equal((byte)0x0F, write.ToStencilDesc().WriteMask);
        Assert.Equal(RHIStencilOp.Replace, write.ToStencilDesc().PassOp);
        Assert.Equal((byte)0x0F, test.ToStencilDesc().ReadMask);
        Assert.Equal(RHICompareFunc.NotEqual, test.ToStencilDesc().Compare);
        Assert.NotEqual(test, RenderStateKey.CreateStencilTest(RHICompareFunc.NotEqual, 0xF0));
    }

    [Fact]
    public void ShaderGraph_SupportsEightNamedTextureSlots()
    {
        var g = new ShaderGraphBuilder("Test/EightTextures");
        var uv = g.Uv0();
        var albedo = g.Sample("BaseColor", uv).Rgb;
        var normal = g.Sample("Normal", uv).Rgb;
        var ramp = g.Sample("Ramp", uv).Rgb;
        var ilm = g.Sample("Ilm", uv).Rgb;
        var face = g.Sample("SdfFace", uv).Rgb;
        var custom = g.Sample("Custom0", uv).Rgb;
        var emissive = g.Sample("Emissive", uv).Rgb;
        var metal = g.Sample("MetalRough", uv).Rgb;
        g.Surface(albedo: albedo + normal + ramp + ilm + face + custom + emissive + metal);
        ShaderGraph graph = g.Build();
        Assert.Equal(8, graph.Parameters.Length);
        var source = ShaderGraphTestEmitters.Compile(graph);
        Assert.Contains("RampTex", source.Hlsl);
        Assert.Contains("IlmTex", source.Hlsl);
        Assert.Contains("SdfFaceTex", source.Hlsl);
        Assert.Contains("CustomTex0", source.Hlsl);
        Assert.Contains("AibouSampleRampTexture", source.Wgsl);
    }

    [Fact]
    public void LegacyBridge_MapsShadingModelCutoffEmissive_PreservesCullNone()
    {
        using var device = new CountingFakeRHIDevice();
        var compiler = new FakeShaderCompiler();
        var shaderLib = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var registry = new MaterialRegistry(shaderLib);

        var legacyPbr = new AibouMaterial
        { Name = "LegacyPbr", ShadingModel = MaterialShadingModel.PbrMetallicRoughness, AlphaCutoff = 0.5f, CullMode = null, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.8f, 0.2f, 0.1f, 1f), [MaterialParameterNames.Emissive] = new Vector4(0.5f, 0.25f, 0f, 0f) } };

        MaterialInstance inst = registry.Resolve(new Aibou.Content.AssetHandle<AibouMaterial>(1), legacyPbr);
        Assert.Equal(ShadingModelId.Pbr, inst.Template.ShadingModel);
        Assert.Equal(RHICullMode.None, inst.RenderState.CullMode);
        Assert.True((inst.Features & ShaderFeatureFlags.AlphaTest) != 0);
        Assert.True((inst.Features & ShaderFeatureFlags.Emissive) != 0);

        var unlit = new AibouMaterial
        {
            Name = "LegacyUnlit",
            ShadingModel = MaterialShadingModel.Unlit,
            CullMode = MaterialCullMode.Back
        };
        MaterialInstance unlitInst = registry.Resolve(new Aibou.Content.AssetHandle<AibouMaterial>(2), unlit);
        Assert.Equal(ShadingModelId.Unlit, unlitInst.Template.ShadingModel);
        Assert.Equal(RHICullMode.Back, unlitInst.RenderState.CullMode);
    }

    [Fact]
    public void PipelineVariantCache_SecondLookupDoesNotCreate()
    {
        using var device = new CountingFakeRHIDevice();
        var compiler = new FakeShaderCompiler();
        var lib = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        ShaderAsset std = lib.FindByName(ShaderLibrary.StandardTemplateName)!;

        var key = new PipelineVariantKey(
            std.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            RenderStateKey.Create(RHICullMode.None, RHIBlendMode.Opaque, RHIDepthMode.ReadWriteLessEqual),
            ShaderPermutationKey.Normalize(ShaderFeatureFlags.None, ShadingModelId.Pbr, std.SupportedFeatures, ShaderPassId.ForwardMain));

        RHIPipelineHandle first = lib.Pipelines.Get(in key);
        RHIPipelineHandle second = lib.Pipelines.Get(in key);

        Assert.Equal(first, second);
        Assert.Equal(1, device.GraphicsPipelineCreateCount);
        Assert.Equal(1, lib.Pipelines.MissCount);
    }

    [Fact]
    public void PipelineVariantCache_SteadyStateLookup_ZeroAlloc()
    {
        using var device = new CountingFakeRHIDevice();
        var compiler = new FakeShaderCompiler();
        var lib = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        ShaderAsset std = lib.FindByName(ShaderLibrary.StandardTemplateName)!;

        var key = new PipelineVariantKey(
            std.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            RenderStateKey.Create(RHICullMode.Back, RHIBlendMode.Opaque, RHIDepthMode.ReadWriteLessEqual),
            ShaderPermutationKey.Normalize(ShaderFeatureFlags.Skinned, ShadingModelId.Pbr, std.SupportedFeatures, ShaderPassId.ForwardMain));

        _ = lib.Pipelines.Get(in key);

        AllocationGate.AssertZeroAllocation(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                RHIPipelineHandle h = lib.Pipelines.Get(in key);
                if (!h.IsValid)
                {
                    throw new InvalidOperationException();
                }
            }
        });
    }

    [Fact]
    public void MaterialInstance_SetScalar_ZeroAlloc()
    {
        using var device = new CountingFakeRHIDevice();
        var compiler = new FakeShaderCompiler();
        var lib = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var registry = new MaterialRegistry(lib);
        Assert.True(registry.TryGetTemplate(ShaderLibrary.StandardTemplateName, out MaterialTemplate? stdTemplate));
        var mat = new MaterialInstance(stdTemplate!);

        Assert.True(mat.Template.TryGetParameterId("roughness", out MaterialParamId roughId));
        Assert.True(mat.Template.TryGetParameterId("baseColor", out MaterialParamId baseColorId));
        Assert.True(roughId.IsValid);
        Assert.True(baseColorId.IsValid);

        AllocationGate.AssertZeroTotalAllocations(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                mat.SetScalar(roughId, 0.25f);
                mat.SetColor(baseColorId, new Vector4(1f, 0.5f, 0.25f, 1f));
            }
        });
    }

    [Fact]
    public void ReloadShaders_CompileFailure_KeepsOldPipelines()
    {
        using var device = new CountingFakeRHIDevice();
        var compiler = new FakeShaderCompiler();
        var lib = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        ShaderAsset std = lib.FindByName(ShaderLibrary.StandardTemplateName)!;

        var key = new PipelineVariantKey(
            std.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            RenderStateKey.Create(RHICullMode.None, RHIBlendMode.Opaque, RHIDepthMode.ReadWriteLessEqual),
            ShaderPermutationKey.Normalize(ShaderFeatureFlags.None, ShadingModelId.Pbr, std.SupportedFeatures, ShaderPassId.ForwardMain));

        RHIPipelineHandle original = lib.Pipelines.Get(in key);
        compiler.FailNext = true;

        bool reloaded = lib.Pipelines.Reload();
        Assert.False(reloaded);
        Assert.NotEmpty(lib.Pipelines.LastReloadErrors);
        Assert.Equal(0, device.PipelineDestroyCount);
        Assert.Equal(original, lib.Pipelines.Get(in key));
    }

    [Fact]
    public void WebGpuDevice_MeshPipeline_ThrowsNotSupported_TierZero()
    {
        using var webGpu = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        IRHIDevice rhi = webGpu;
        Assert.Equal(0, rhi.Capabilities.MeshShaderTier);
        var desc = new RHIMeshPipelineDesc { MeshShaderBytecode = new byte[] { 1, 2, 3, 4 } };
        Assert.Throws<NotSupportedException>(() => rhi.CreateMeshPipeline(desc));
    }

    [Fact]
    public void RegisterShaderGraph_MaterialTemplateExposesGraphParameters()
    {
        using var device = new CountingFakeRHIDevice();
        var lib = new ShaderLibrary(device, new FakeShaderCompiler(), graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var g = new ShaderGraphBuilder("Test/GraphParams");
        Expr<float> speed = g.Param("Speed", 0.75f);
        Expr<Vector3> tint = g.Param("Tint", new Vector3(0.1f, 0.2f, 0.3f));
        Expr<Vector4> detail = g.Sample("Detail", g.Uv0() * speed);
        g.Surface(albedo: detail.Rgb * tint);
        ShaderGraph graph = g.Build();

        ShaderAsset asset = lib.RegisterShaderGraph(graph);
        Assert.Same(asset, lib.RegisterShaderGraph(g.Build()));
        Assert.Same(graph, asset.Graph);
        Assert.Equal("Generated/Test_GraphParams", asset.SurfacePath);
        Assert.True(lib.SourceProvider.TryReadSource("Hlsl/Generated/Test_GraphParams.surface.hlsl", out _));
        Assert.False(lib.SourceProvider.TryReadSource("Wgsl/Generated/Test_GraphParams.surface.wgsl", out _));

        var template = new MaterialTemplate(graph.Name, asset, ShadingModelId.Pbr);
        Assert.True(template.TryGetTextureSlot("Detail", out MaterialTextureSlot detailSlot));
        Assert.Equal(MaterialTextureSlot.BaseColor, detailSlot);
        Assert.True(template.TryGetParameterId("Speed", out MaterialParamId speedId));
        Assert.Equal(MaterialParamKind.CustomScalar, speedId.Kind);
        Assert.True(template.TryGetParameterId("Tint", out MaterialParamId tintId));
        Assert.Equal(MaterialParamKind.CustomVector, tintId.Kind);

        var instance = new MaterialInstance(template);
        Span<float> custom = MemoryMarshal.Cast<MaterialCustomArray, float>(MemoryMarshal.CreateSpan(ref instance.CustomData, 1));
        Assert.Equal(0.75f, custom[speedId.ByteOffset / sizeof(float)]);
        Assert.Equal(0.2f, custom[tintId.ByteOffset / sizeof(float) + 1]);

        instance.SetColor(tintId, new Vector4(1f, 0.5f, 0.25f, 0f));
        instance.SetScalar(speedId, 3f);
        Assert.Equal(0.5f, custom[tintId.ByteOffset / sizeof(float) + 1]);
        Assert.Equal(3f, custom[speedId.ByteOffset / sizeof(float)]);

        MaterialParamId extra = template.RegisterCustomScalar("Extra");
        Assert.NotEqual(speedId.ByteOffset, extra.ByteOffset);
        Assert.False(extra.ByteOffset / 16 == tintId.ByteOffset / 16);
    }

    [Fact]
    public void WgslParity_AllBuiltInTemplates()
    {
        var generated = new InMemoryShaderSourceProvider();
        var pp = new ShaderPreprocessor(new CompositeShaderSourceProvider(generated, new Aibou.Shaders.Generated.GeneratedShaderSourceProvider()));

        ShaderGraph[] graphs = [BuiltInShaderGraphs.StandardPbr(), BuiltInShaderGraphs.MToon(), BuiltInShaderGraphs.Unlit()];
        var surfaces = new List<string>();
        foreach (ShaderGraph graph in graphs)
        {
            string path = ShaderLibrary.GetGeneratedSurfacePath(graph.Name, wgsl: true);
            generated.SetSource(path, ShaderGraphTestEmitters.Compile(graph).Wgsl);
            surfaces.Add(path);
        }
        (string PassPath, string ExpectedEntry)[] passes =
        [
            ("Wgsl/Passes/ForwardMain.wgsl", "fn MainPS("),
            ("Wgsl/Passes/Transparent.wgsl", "fn TransparentPS("),
            ("Wgsl/Passes/ShadowCaster.wgsl", "fn ShadowVS("),
            ("Wgsl/Passes/RsmCaster.wgsl", "fn RsmPS(")
        ];

        var defines = new HashSet<string>(StringComparer.Ordinal) { "AIBOU_BACKEND_WGSL" };

        foreach (string surface in surfaces)
        {
            var virtualIncludes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AibouSurface"] = surface,
                ["AibouSurfaceModule"] = string.Empty
            };
            foreach ((string passPath, string expectedEntry) in passes)
            {
                string flattened = pp.Preprocess(passPath, defines, virtualIncludes, emitLineDirectives: false);
                Assert.DoesNotContain("#include", flattened, StringComparison.Ordinal);
                Assert.DoesNotContain("#ifdef", flattened, StringComparison.Ordinal);
                Assert.DoesNotContain("#ifndef", flattened, StringComparison.Ordinal);
                Assert.DoesNotContain("#endif", flattened, StringComparison.Ordinal);
                Assert.Contains(expectedEntry, flattened, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ShaderLibrary_IncludeBuiltInShadersFalse_And_RemoveBuiltIns_DisablesFallback()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        var compiler = new PrecompiledWgslShaderCompiler();

        var stripped = new ShaderLibrary(device, compiler, extraProvider: null, includeBuiltInShaders: false, graphEmitter: new WgslGraphEmitter());
        Assert.Null(stripped.BuiltInSources);
        Assert.False(stripped.SourceProvider.TryReadSource("Wgsl/Passes/PostProcess.wgsl", out _));
        Assert.Null(stripped.GetAsset(1));

        var withBuiltIns = new ShaderLibrary(device, compiler, graphEmitter: new WgslGraphEmitter());
        ShaderAsset webStandard = withBuiltIns.FindByName(ShaderLibrary.StandardTemplateName)!;
        Assert.True(withBuiltIns.SourceProvider.TryReadSource(ShaderLibrary.ResolveSurfacePath(webStandard.SurfacePath!, wgsl: true), out _));
        Assert.False(withBuiltIns.SourceProvider.TryReadSource(ShaderLibrary.ResolveSurfacePath(webStandard.SurfacePath!, wgsl: false), out _));
        Assert.NotNull(withBuiltIns.BuiltInSources);
        Assert.True(withBuiltIns.SourceProvider.TryReadSource("Wgsl/Passes/PostProcess.wgsl", out _));
        Assert.True(withBuiltIns.SourceProvider.Remove(withBuiltIns.BuiltInSources!));
        Assert.False(withBuiltIns.SourceProvider.TryReadSource("Wgsl/Passes/PostProcess.wgsl", out _));
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    [Fact]
    public void ToonLighting_UsesDrawFlagBits12To13_AndDefaultsToLit()
    {
        using var device = new CountingFakeRHIDevice();
        var registry = new MaterialRegistry(new ShaderLibrary(device, new FakeShaderCompiler(),
            graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter()));
        MaterialInstance inst = registry.Resolve(new AssetHandle<AibouMaterial>(1),
            new AibouMaterial { Name = "Toon", ShadingModel = MaterialShadingModel.MToon });

        Assert.Equal(MaterialToonLighting.Lit, inst.ToonLighting);
        Assert.Equal(0u, inst.DrawFlags & (uint)MaterialDrawFlags.ToonLightingMask);
        inst.IlmChannelLayout = IlmChannelLayout.GuiltyGear;
        inst.ToonLighting = MaterialToonLighting.SubsurfaceProfile;
        Assert.Equal(3u << 12, inst.DrawFlags & (uint)MaterialDrawFlags.ToonLightingMask);
        Assert.Equal(IlmChannelLayout.GuiltyGear, inst.IlmChannelLayout);
        Assert.Throws<ArgumentOutOfRangeException>(() => inst.ToonLighting = (MaterialToonLighting)4);
    }

    [Fact]
    public void ToonSubsurfaceParameters_ApplyToInstance_WithoutConsumingCustomScalarSlots()
    {
        using var device = new CountingFakeRHIDevice();
        var registry = new MaterialRegistry(new ShaderLibrary(device, new FakeShaderCompiler(),
            graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter()));
        var material = new AibouMaterial { Name = "Fur", ShadingModel = MaterialShadingModel.MToon, ShaderTemplate = "Aibou/MToon" };
        material.SetScalar(MaterialParameterNames.ToonLighting, 3f);
        material.SetScalar(MaterialParameterNames.SubsurfaceProfile, (float)ToonDiffusionProfile.Fur);
        material.SetScalar(MaterialParameterNames.SubsurfaceStrength, 1.25f);
        material.SetScalar(MaterialParameterNames.ToonUnlitExposure, 2f);
        material.SetVector(MaterialParameterNames.SubsurfaceColor, new Vector4(0.5f, 0.6f, 0.9f, 1f));

        MaterialInstance inst = registry.Resolve(new AssetHandle<AibouMaterial>(9), material);

        Assert.Equal(MaterialToonLighting.SubsurfaceProfile, inst.ToonLighting);
        ToonSubsurfaceSettings fur = ToonSubsurfaceSettings.FromProfile(ToonDiffusionProfile.Fur);
        Assert.Equal(fur.RadiusMillimeters, inst.Subsurface.RadiusMillimeters);
        Assert.Equal(1.25f, inst.Subsurface.Strength);
        Assert.Equal(new Vector3(0.5f, 0.6f, 0.9f), inst.Subsurface.ScatterColor);
        Assert.Equal(2f, inst.ToonUnlitExposure);
        Assert.False(inst.Template.TryGetParameterId(MaterialParameterNames.SubsurfaceStrength, out _));

        material.SetScalar(MaterialParameterNames.ToonLighting, 5f);
        Assert.Throws<InvalidDataException>(() => registry.Resolve(new AssetHandle<AibouMaterial>(10), material));
    }

    [Fact]
    public void OutlineMinPixelWidth_AppliesToInstanceClampedWithoutConsumingCustomScalarSlots()
    {
        using var device = new CountingFakeRHIDevice();
        var registry = new MaterialRegistry(new ShaderLibrary(device, new FakeShaderCompiler(),
            graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter()));
        var material = new AibouMaterial { Name = "Hair", ShadingModel = MaterialShadingModel.MToon, ShaderTemplate = "Aibou/MToon" };
        material.SetScalar(MaterialParameterNames.OutlineWidth, 0.002f);
        material.SetScalar(MaterialParameterNames.OutlineMinPixelWidth, 1.25f);

        MaterialInstance inst = registry.Resolve(new AssetHandle<AibouMaterial>(11), material);

        Assert.Equal(1.25f, inst.OutlineMinPixelWidth);
        Assert.False(inst.Template.TryGetParameterId(MaterialParameterNames.OutlineMinPixelWidth, out _));
        uint version = inst.Version;
        inst.OutlineMinPixelWidth = 99f;
        Assert.Equal(16f, inst.OutlineMinPixelWidth);
        Assert.NotEqual(version, inst.Version);
        inst.OutlineMinPixelWidth = float.NaN;
        Assert.Equal(0f, inst.OutlineMinPixelWidth);
        Assert.Equal(0f, registry.Resolve(new AssetHandle<AibouMaterial>(12), new AibouMaterial { Name = "Eye" }).OutlineMinPixelWidth);
    }

    [Fact]
    public void MaterialJson_RejectsInvalidToonLightingModes()
    {
        static MaterialAssetDto Parse(string json) => JsonSerializer.Deserialize(json, MaterialJsonContext.Default.MaterialAssetDto)!;

        MaterialAssetValidator.Validate(Parse("""{ "version": 1, "template": "Aibou/MToon", "scalars": { "toonLighting": 2, "subsurfaceProfile": 3 } }"""));
        Assert.Throws<InvalidDataException>(() => MaterialAssetValidator.Validate(
            Parse("""{ "version": 1, "template": "Aibou/MToon", "scalars": { "toonLighting": 1.5 } }""")));
        Assert.Throws<InvalidDataException>(() => MaterialAssetValidator.Validate(
            Parse("""{ "version": 1, "template": "Aibou/MToon", "scalars": { "subsurfaceProfile": 4 } }""")));
        Assert.Throws<InvalidDataException>(() => MaterialAssetValidator.Validate(
            Parse("""{ "version": 1, "template": "Aibou/Standard", "scalars": { "toonLighting": 1 } }""")));
    }

    [Theory]
    [InlineData(MaterialRenderProfile.MToonUnlit, ShadingModelId.MToon, MaterialToonLighting.Unlit)]
    [InlineData(MaterialRenderProfile.MToonLit, ShadingModelId.MToon, MaterialToonLighting.Lit)]
    [InlineData(MaterialRenderProfile.ToonSubsurface, ShadingModelId.MToon, MaterialToonLighting.Subsurface)]
    [InlineData(MaterialRenderProfile.ToonSubsurfaceProfile, ShadingModelId.MToon, MaterialToonLighting.SubsurfaceProfile)]
    [InlineData(MaterialRenderProfile.Pbr, ShadingModelId.Pbr, MaterialToonLighting.Lit)]
    [InlineData(MaterialRenderProfile.Custom, ShadingModelId.Unlit, MaterialToonLighting.Lit)]
    public void ProfileOverrides_ApplyEachProfile_KeepAuthoredStateAndIsolateSharedHandles(
        MaterialRenderProfile profile, ShadingModelId expectedModel, MaterialToonLighting expectedLighting)
    {
        using var harness = new ProfileHarness();
        AibouMaterial source = harness.SourceMaterial;
        MaterialInstance shared = harness.Registry.Resolve(harness.Source, source);
        uint sharedVersion = shared.Version;

        MaterialInstance derived = harness.Overrides.Apply(harness.AvatarA, profile, customTemplate: "Custom/ToonProbe");

        Assert.Equal(expectedModel, derived.Template.ShadingModel);
        Assert.Equal(expectedLighting, derived.ToonLighting);
        Assert.NotSame(shared, derived);
        Assert.Equal(sharedVersion, shared.Version);
        Assert.Equal(MaterialToonLighting.Lit, shared.ToonLighting);
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out RenderInstance a));
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarB, out RenderInstance b));
        Assert.NotEqual(harness.Source.Id, a.Material.Id);
        Assert.Equal(harness.Source.Id, b.Material.Id);
        Assert.True(harness.Content.TryGetMaterial(a.Material, out AibouMaterial? copy));
        Assert.Equal(source.BlendMode, copy!.BlendMode);
        Assert.Equal(source.CullMode, copy.CullMode);
        Assert.Equal(source.DoubleSided, copy.DoubleSided);
        Assert.Equal(source.AlphaCutoff, copy.AlphaCutoff);
        Assert.Equal(source.GetTexture(MaterialParameterNames.BaseColor).Id, copy.GetTexture(MaterialParameterNames.BaseColor).Id);
        Assert.Equal(source.GetVector(MaterialParameterNames.BaseColor), copy.GetVector(MaterialParameterNames.BaseColor));
        Assert.Equal(RHICullMode.None, derived.RenderState.CullMode);
        Assert.True((derived.Features & ShaderFeatureFlags.AlphaTest) != 0);

        Assert.True(harness.Overrides.Clear(harness.AvatarA));
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out a));
        Assert.Equal(harness.Source, a.Material);
        Assert.Equal(0, harness.Overrides.ActiveCount);
    }

    [Fact]
    public void ProfileOverrides_SwitchMixedSlots_ReuseToonCopy_AndReleaseOnClear()
    {
        using var harness = new ProfileHarness();
        int cachedBefore = harness.Registry.InstanceCount;

        MaterialInstance unlit = harness.Overrides.Apply(harness.AvatarA, MaterialRenderProfile.MToonUnlit);
        harness.Overrides.Apply(harness.AvatarB, MaterialRenderProfile.Pbr);
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out RenderInstance toonInstance));

        var fur = ToonSubsurfaceSettings.FromProfile(ToonDiffusionProfile.Fur);
        MaterialInstance profiled = harness.Overrides.Apply(harness.AvatarA, MaterialRenderProfile.ToonSubsurfaceProfile, fur);
        Assert.Same(unlit, profiled);
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out RenderInstance stillToon));
        Assert.Equal(toonInstance.Material, stillToon.Material);
        Assert.Equal(fur.RadiusMillimeters, profiled.Subsurface.RadiusMillimeters);
        Assert.Equal(MaterialToonLighting.SubsurfaceProfile, profiled.ToonLighting);
        Assert.True(harness.Overrides.TryGetProfile(harness.AvatarB, out MaterialRenderProfile other));
        Assert.Equal(MaterialRenderProfile.Pbr, other);

        MaterialInstance pbr = harness.Overrides.Apply(harness.AvatarA, MaterialRenderProfile.Pbr);
        Assert.Equal(ShadingModelId.Pbr, pbr.Template.ShadingModel);
        Assert.False(harness.Registry.TryGetInstance(toonInstance.Material, out _));
        Assert.False(harness.Content.Release(toonInstance.Material));

        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out RenderInstance pbrInstance));
        harness.Overrides.ClearAll();
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out RenderInstance a));
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarB, out RenderInstance b));
        Assert.Equal(harness.Source, a.Material);
        Assert.Equal(harness.Source, b.Material);
        Assert.False(harness.Registry.TryGetInstance(pbrInstance.Material, out _));
        Assert.Equal(cachedBefore, harness.Registry.InstanceCount);
        Assert.False(harness.Overrides.Clear(harness.AvatarA));
    }

    [Fact]
    public void ProfileOverrides_PreserveSourceUntilClearEvenUnderEviction()
    {
        using var harness = new ProfileHarness();
        harness.Overrides.Apply(harness.AvatarA, MaterialRenderProfile.ToonSubsurface);
        harness.Overrides.Apply(harness.AvatarA, MaterialRenderProfile.Pbr);
        harness.Content.EvictUnused(long.MaxValue);
        Assert.True(harness.Overrides.Clear(harness.AvatarA));
        Assert.True(harness.Content.TryGetMaterial(harness.Source, out var original));
        Assert.Same(harness.SourceMaterial, original);
        Assert.False(harness.Content.Release(harness.Source));
    }

    [Fact]
    public void ProfileOverrides_CustomWithoutRegisteredTemplate_ThrowsWithoutChangingTheInstance()
    {
        using var harness = new ProfileHarness();

        var missing = Assert.Throws<InvalidOperationException>(() =>
            harness.Overrides.Apply(harness.AvatarA, MaterialRenderProfile.Custom, customTemplate: "Custom/Missing"));
        Assert.Contains("Custom/Missing", missing.Message, StringComparison.Ordinal);
        Assert.Contains("RegisterTemplate", missing.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => harness.Overrides.Apply(harness.AvatarA, MaterialRenderProfile.Custom));
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out RenderInstance a));
        Assert.Equal(harness.Source, a.Material);
        Assert.Equal(0, harness.Overrides.ActiveCount);
    }

    [Fact]
    public void MaterialCatalog_ResolvesStableSurfaceAndCustomProfileUsesItsMergedPassFamily()
    {
        using var harness = new ProfileHarness();
        (GeneratedShaderModule module, ShaderSurfaceReference surface) = CreateSurfaceModule();
        MaterialTemplate template = harness.Registry.RegisterSurface(surface, module);
        MaterialTemplate repeated = harness.Registry.RegisterSurface(surface, module);

        Assert.Same(template, repeated);
        Assert.True(harness.Registry.TryGetTemplate(surface, out MaterialTemplate? resolved));
        Assert.Same(template, resolved);
        Assert.Equal(surface, template.Surface);
        Assert.NotEqual(ShaderLibrary.StandardTemplateName, template.Name);
        Assert.True(harness.Registry.TryGetTemplate(ShaderLibrary.StandardTemplateName, out MaterialTemplate? standard));
        Assert.NotEqual(standard!.Shader.Id, template.Shader.Id);
        Assert.Equal(standard.Shader.Graph?.ContentHash, template.Shader.Graph?.ContentHash);
        Assert.Equal("Passes/ForwardMain", template.Shader.GetPass(ShaderPassId.ForwardMain)!.LogicalPath);
        Assert.Equal("Game/Surface", template.Shader.GetPass(ShaderPassId.Outline)!.LogicalPath);
        Assert.Equal(
            new ShaderProgramReference(surface.ContractAssetId, Guid.Parse(module.Contract!.Surfaces.Single().Passes.Single().ProgramId)),
            template.Shader.GetProgramReference(ShaderPassId.Outline));

        AibouMaterial stableSurfaceMaterial = new()
        {
            Name = "Painted",
            ShaderSurfaceContractId = surface.ContractAssetId,
            ShaderSurfaceId = surface.SurfaceId
        };
        AssetHandle<AibouMaterial> stableSurfaceHandle = harness.Content.RegisterMaterial(stableSurfaceMaterial);
        MaterialInstance resolvedMaterial = harness.Registry.Resolve(stableSurfaceHandle, stableSurfaceMaterial);
        Assert.Same(template, resolvedMaterial.Template);

        MaterialInstance custom = harness.Overrides.Apply(
            harness.AvatarA,
            MaterialRenderProfile.Custom,
            surface);
        MaterialInstance reused = harness.Overrides.Apply(
            harness.AvatarA,
            MaterialRenderProfile.Custom,
            surface);
        Assert.Same(custom, reused);
        Assert.Equal(surface, custom.Template.Surface);
        Assert.True(harness.Overrides.Clear(harness.AvatarA));
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out RenderInstance restored));
        Assert.Equal(harness.Source, restored.Material);
    }

    [Fact]
    public void ProfileOverrides_PbrToGeneratedSurfaceCustomProfilePreservesStableIdentityAndCustomRows()
    {
        using var harness = new ProfileHarness();
        (GeneratedShaderModule module, ShaderSurfaceReference surface) = CreateSurfaceModule(layoutVersion: 2);
        MaterialTemplate target = harness.Registry.RegisterSurface(surface, module);
        Vector4 baseColor = new(0.8f, 0.6f, 0.4f, 1f);
        Vector4 customRow = new(0.2f, 0.3f, 0.4f, 0.5f);
        var sourceMaterial = new AibouMaterial
        {
            Name = "SurfaceSource",
            ShadingModel = MaterialShadingModel.Custom,
            ShaderSurfaceContractId = surface.ContractAssetId,
            ShaderSurfaceId = surface.SurfaceId,
            ShaderSurfaceLayoutVersion = target.SurfaceLayoutVersion
        };
        sourceMaterial.SetVector(MaterialParameterNames.BaseColor, baseColor);
        sourceMaterial.SetVector(MaterialParameterNames.Custom0, customRow);
        AssetHandle<AibouMaterial> source = harness.Content.RegisterMaterial(sourceMaterial);
        MaterialInstance original = harness.Registry.Resolve(source, sourceMaterial);
        Assert.True(harness.Scene.SetMaterial(harness.AvatarA, source));

        MaterialInstance pbr = harness.Overrides.Apply(harness.AvatarA, MaterialRenderProfile.Pbr);
        Assert.Equal(ShadingModelId.Pbr, pbr.Template.ShadingModel);
        MaterialInstance custom = harness.Overrides.Apply(
            harness.AvatarA,
            MaterialRenderProfile.Custom,
            surface);

        Assert.Equal(surface, custom.Template.Surface);
        Assert.Equal(target.SurfaceLayoutVersion, custom.Template.SurfaceLayoutVersion);
        Assert.Equal(customRow, custom.CustomData[0]);
        Assert.True(harness.Registry.TryGetInstance(source, out MaterialInstance? originalCached));
        Assert.Same(original, originalCached);
        Assert.Equal(baseColor, original.Params.BaseColor);
        Assert.True(harness.Overrides.Clear(harness.AvatarA));
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out RenderInstance restored));
        Assert.Equal(source, restored.Material);
    }

    [Fact]
    public void SurfaceReload_UpdatesCompatibleDefaultsPreservesInstanceOverridesAndDestroysOldPipelines()
    {
        using var device = new CountingFakeRHIDevice();
        var compiler = new FakeShaderCompiler();
        var library = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var registry = new MaterialRegistry(library);
        ShaderSurfaceParameterDescriptor initialTint = new("Tint", 0, true, 0.1f, 0.2f, 0.3f, 1f);
        (GeneratedShaderModule initial, ShaderSurfaceReference surface) =
            CreateSurfaceModule(parameters: [initialTint]);
        MaterialTemplate template = registry.RegisterSurface(surface, initial);

        AibouMaterial defaultMaterial = new()
        {
            Name = "SurfaceDefault",
            ShaderSurfaceContractId = surface.ContractAssetId,
            ShaderSurfaceId = surface.SurfaceId
        };
        AibouMaterial overriddenMaterial = new()
        {
            Name = "SurfaceOverride",
            ShaderSurfaceContractId = surface.ContractAssetId,
            ShaderSurfaceId = surface.SurfaceId
        };
        Vector4 instanceOverride = new(0.1f, 0.2f, 0.3f, 1f);
        overriddenMaterial.SetVector("Tint", instanceOverride);
        MaterialInstance defaultInstance = registry.Resolve(new AssetHandle<AibouMaterial>(1), defaultMaterial);
        MaterialInstance overriddenInstance = registry.Resolve(new AssetHandle<AibouMaterial>(2), overriddenMaterial);

        PipelineVariantKey key = new(
            template.Shader.Id,
            ShaderPassId.Outline,
            PipelineVariantCache.TargetLayoutOutline,
            default,
            default);
        RHIPipelineHandle previousPipeline = library.Pipelines.Get(key);
        int previousVersion = template.SurfaceLayoutVersion;
        Vector4 nextDefault = new(0.4f, 0.5f, 0.6f, 1f);
        (GeneratedShaderModule replacement, _) = CreateSurfaceModuleLike(
            initial,
            hlslSource: "hlsl helper revision two",
            wgslSource: "wgsl helper revision two",
            parameters: [new ShaderSurfaceParameterDescriptor("Tint", 0, true, nextDefault.X, nextDefault.Y, nextDefault.Z, nextDefault.W)]);

        Assert.True(registry.TryReloadSurface(surface, replacement, out IReadOnlyList<string> errors), string.Join(Environment.NewLine, errors));

        Assert.Empty(errors);
        Assert.Same(template.Shader, registry.ResolveSurface(surface));
        Assert.True(registry.TryGetTemplate(surface, out MaterialTemplate? current));
        Assert.Same(template, current);
        Assert.Equal(previousVersion, template.SurfaceLayoutVersion);
        Assert.Equal(nextDefault, template.DefaultCustomData[0]);
        Assert.Equal(nextDefault, defaultInstance.CustomData[0]);
        Assert.Equal(instanceOverride, overriddenInstance.CustomData[0]);
        Assert.Equal(1, device.PipelineDestroyCount);
        Assert.NotEqual(previousPipeline, library.Pipelines.Get(key));
    }

    [Fact]
    public void SurfaceReload_CompilerFailureRetainsLastGoodStateAndCodeSinkIgnoresIdleChanges()
    {
        using var device = new CountingFakeRHIDevice();
        var compiler = new FakeShaderCompiler();
        var library = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var registry = new MaterialRegistry(library);
        (GeneratedShaderModule initial, ShaderSurfaceReference surface) = CreateSurfaceModule();
        MaterialTemplate template = registry.RegisterSurface(surface, initial);
        ShaderAsset shader = template.Shader;
        string sourcePath = ShaderSourcePathResolver.Resolve("Game/Surface", RHIShaderTarget.Hlsl6_6);
        Assert.True(library.InMemorySources.TryReadSource(sourcePath, out string previousSource));

        PipelineVariantKey key = new(
            shader.Id,
            ShaderPassId.Outline,
            PipelineVariantCache.TargetLayoutOutline,
            default,
            default);
        RHIPipelineHandle previousPipeline = library.Pipelines.Get(key);
        string? previousFingerprint = shader.HlslSurfaceFingerprint;

        (GeneratedShaderModule replacement, _) = CreateSurfaceModuleLike(
            initial,
            hlslSource: "hlsl helper revision that fails",
            wgslSource: "wgsl helper revision two");
        compiler.FailNext = true;
        Assert.False(registry.TryReloadSurface(surface, replacement, out IReadOnlyList<string> errors));

        Assert.NotEmpty(errors);
        Assert.Contains(errors, static error => error.Contains("Simulated shader compile failure.", StringComparison.Ordinal));
        Assert.Same(shader, template.Shader);
        Assert.Equal(previousFingerprint, shader.HlslSurfaceFingerprint);
        Assert.True(library.InMemorySources.TryReadSource(sourcePath, out string restoredSource));
        Assert.Equal(previousSource, restoredSource);
        Assert.Equal(previousPipeline, library.Pipelines.Get(key));
        Assert.Equal(0, device.PipelineDestroyCount);

        compiler.FailNext = false;
        Assert.True(registry.TryReloadSurface(surface, replacement, out errors), string.Join(Environment.NewLine, errors));
        Assert.Empty(errors);
        Assert.NotEqual(previousPipeline, library.Pipelines.Get(key));
        Assert.Equal(1, device.PipelineDestroyCount);

        int factoryCalls = 0;
        IReadOnlyList<string>? callbackErrors = null;
        IChangeSink sink = registry.CreateSurfaceReloadSink(
            surface,
            () =>
            {
                factoryCalls++;
                return replacement;
            },
            errorsFromReload => callbackErrors = errorsFromReload);
        AssetChange idleChange = new(AssetKind.Material, 1, 2);
        sink.OnAssetChanged(in idleChange);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            sink.OnAssetChanged(in idleChange);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, factoryCalls);
        Assert.Null(callbackErrors);
        Assert.Equal(0, allocated);

        AssetChange codeChange = new(AssetKind.Code, 0, 1);
        sink.OnAssetChanged(in codeChange);
        Assert.Equal(1, factoryCalls);
        Assert.Null(callbackErrors);
    }

    [Fact]
    public void MaterialCatalog_RejectsForeignAndUnregisteredSurfaceIdentities()
    {
        using var harness = new ProfileHarness();
        (GeneratedShaderModule module, ShaderSurfaceReference surface) = CreateSurfaceModule();
        ShaderSurfaceReference foreign = new(Guid.NewGuid(), surface.SurfaceId);

        Assert.Throws<ArgumentException>(() => harness.Registry.RegisterSurface(foreign, module));
        Assert.Throws<InvalidOperationException>(() => harness.Registry.ResolveSurface(foreign));
        Assert.Throws<InvalidOperationException>(() =>
            harness.Overrides.Apply(harness.AvatarA, MaterialRenderProfile.Custom, foreign));
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out RenderInstance unchanged));
        Assert.Equal(harness.Source, unchanged.Material);
        Assert.Equal(0, harness.Overrides.ActiveCount);
    }

    [Fact]
    public void MaterialCatalog_ResolvesGeneratedSourcesWhenSurfacePathsAreOmitted()
    {
        using var harness = new ProfileHarness();
        (GeneratedShaderModule module, ShaderSurfaceReference surface) = CreateSurfaceModule(logicalPath: null);

        MaterialTemplate template = harness.Registry.RegisterSurface(surface, module);
        ShaderPassSource outline = template.Shader.GetPass(ShaderPassId.Outline)!;

        Assert.Equal("Surface", outline.LogicalPath);
        Assert.True(harness.Library.InMemorySources.TryReadSource(
            outline.ResolvePath(RHIShaderTarget.Hlsl6_6),
            out string hlsl));
        Assert.Equal("hlsl source", hlsl);
        Assert.True(harness.Library.InMemorySources.TryReadSource(
            outline.ResolvePath(RHIShaderTarget.Wgsl),
            out string wgsl));
        Assert.Equal("wgsl source", wgsl);
    }

    [Fact]
    public void MaterialCatalog_ResolvesBoundedGraphByStableAssetIdForCustomProfile()
    {
        using var harness = new ProfileHarness();
        var builder = new ShaderGraphBuilder("Game/CatalogGraph");
        builder.Surface(albedo: builder.Param("Tint", Vector3.One));
        ShaderGraphAsset asset = ShaderGraphAsset.Create(Guid.NewGuid().ToString("D"), builder.Build());

        MaterialTemplate template = harness.Registry.RegisterGraph(asset);
        Assert.True(harness.Registry.TryGetGraphTemplate(asset.AssetId, out MaterialTemplate? byId));
        Assert.Same(template, byId);
        Assert.True(harness.Registry.TryGetTemplate(asset.AssetId, out MaterialTemplate? byAssetId));
        Assert.Same(template, byAssetId);

        MaterialInstance derived = harness.Overrides.Apply(
            harness.AvatarA,
            MaterialRenderProfile.Custom,
            asset);
        Assert.Equal(asset.Graph.Name, derived.Template.Name);
        Assert.Equal(asset.AssetId, derived.Template.Shader.GraphAsset!.AssetId);
        Assert.True(harness.Overrides.Clear(harness.AvatarA));
        Assert.True(harness.Scene.TryGetInstance(harness.AvatarA, out RenderInstance restored));
        Assert.Equal(harness.Source, restored.Material);
    }

    private sealed class ProfileHarness : IDisposable
    {
        private readonly CountingFakeRHIDevice _device = new();

        public ProfileHarness()
        {
            Content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
            var library = new ShaderLibrary(_device, new FakeShaderCompiler(),
                graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
            Library = library;
            Registry = new MaterialRegistry(library, Content);
            Registry.RegisterTemplate(new MaterialTemplate("Custom/ToonProbe", library.FindByName("Aibou/Unlit")!, ShadingModelId.Unlit));
            SourceMaterial = new AibouMaterial
            {
                Name = "SharedSkin",
                ShadingModel = MaterialShadingModel.MToon,
                ShaderTemplate = "Aibou/MToon",
                BlendMode = MaterialBlendMode.Opaque,
                CullMode = MaterialCullMode.None,
                DoubleSided = true,
                AlphaCutoff = 0.4f
            };
            SourceMaterial.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.9f, 0.85f, 0.8f, 1f));
            SourceMaterial.SetTexture(MaterialParameterNames.BaseColor, new AssetHandle<AibouTexture>(4242));
            Source = Content.RegisterMaterial(SourceMaterial);
            Scene = new RenderScene(16);
            AvatarA = Scene.AddInstance(new AssetHandle<AibouMesh>(1), Source, Matrix4x4.Identity);
            AvatarB = Scene.AddInstance(new AssetHandle<AibouMesh>(1), Source, Matrix4x4.Identity);
            Overrides = new MaterialProfileOverrides(Scene, Registry, Content);
        }

        public ContentManager Content { get; }
        public ShaderLibrary Library { get; }
        public MaterialRegistry Registry { get; }
        public AibouMaterial SourceMaterial { get; }
        public AssetHandle<AibouMaterial> Source { get; }
        public RenderScene Scene { get; }
        public uint AvatarA { get; }
        public uint AvatarB { get; }
        public MaterialProfileOverrides Overrides { get; }

        public void Dispose()
        {
            Overrides.Dispose();
            Content.Dispose();
            _device.Dispose();
        }
    }

    private static (GeneratedShaderModule Module, ShaderSurfaceReference Surface) CreateSurfaceModule(
        string? logicalPath = "Game/Surface",
        string hlslSource = "hlsl source",
        string wgslSource = "wgsl source",
        Guid? contractId = null,
        Guid? vertexId = null,
        Guid? pixelId = null,
        Guid? programId = null,
        Guid? surfaceId = null,
        int layoutVersion = 1,
        IReadOnlyList<ShaderSurfaceParameterDescriptor>? parameters = null)
    {
        Guid contractAssetId = contractId ?? Guid.NewGuid();
        Guid vertexEntryId = vertexId ?? Guid.NewGuid();
        Guid pixelEntryId = pixelId ?? Guid.NewGuid();
        Guid programAssetId = programId ?? Guid.NewGuid();
        Guid surfaceAssetId = surfaceId ?? Guid.NewGuid();
        ShaderInterfaceVariable[] targets = Enumerable.Range(0, 4)
            .Select(index => new ShaderInterfaceVariable(
                $"Target{index}", $"SV_Target{index}", "float4", index, systemValue: "Target"))
            .ToArray();
        var contract = new ShaderContract(
            contractAssetId.ToString("D"),
            "Game/SurfaceModule",
            ShaderContractKind.Template,
            entries:
            [
                new ShaderContractEntry(vertexEntryId.ToString("D"), "SurfaceVS", ShaderContractStage.Vertex, new ShaderStageSignature()),
                new ShaderContractEntry(pixelEntryId.ToString("D"), "SurfacePS", ShaderContractStage.Pixel, new ShaderStageSignature(outputs: targets))
            ],
            programs:
            [
                new ShaderProgramDescriptor(programAssetId.ToString("D"), "OutlineProgram", ShaderProgramKind.Graphics,
                    [vertexEntryId.ToString("D"), pixelEntryId.ToString("D")])
            ],
            surfaces:
            [
                new ShaderSurfaceDescriptor(
                    surfaceAssetId.ToString("D"),
                    "Paint",
                    [programAssetId.ToString("D")],
                    ShaderSurfaceFamily.Standard,
                    [new ShaderSurfacePassDescriptor(ShaderSurfacePass.Outline, programAssetId.ToString("D"))],
                    hasEvaluator: false,
                    maxDisplacement: 0f,
                    hasCoverage: false,
                    hasLightEvaluator: false,
                    layoutVersion: layoutVersion,
                    parameters: parameters)
            ],
            logicalPath: logicalPath);
        var module = new GeneratedShaderModule(
            contract.Name,
            [
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, hlslSource, "Surface.hlsl"),
                new GeneratedShaderArtifact(ShaderLanguage.Wgsl, wgslSource, "Surface.wgsl")
            ],
            [
                new GeneratedShaderEntry("SurfaceVS", ShaderStageKind.Vertex),
                new GeneratedShaderEntry("SurfacePS", ShaderStageKind.Pixel)
            ],
            ShaderFeature.None,
            contract);
        return (module, new ShaderSurfaceReference(contractAssetId, surfaceAssetId));
    }

    private static (GeneratedShaderModule Module, ShaderSurfaceReference Surface) CreateSurfaceModuleLike(
        GeneratedShaderModule source,
        string hlslSource,
        string wgslSource,
        IReadOnlyList<ShaderSurfaceParameterDescriptor>? parameters = null)
    {
        ShaderContract contract = source.Contract!;
        ShaderContractEntry[] entries = contract.Entries.ToArray();
        ShaderProgramDescriptor[] programs = contract.Programs.ToArray();
        ShaderSurfaceDescriptor surface = contract.Surfaces.Single();
        return CreateSurfaceModule(
            contract.LogicalPath,
            hlslSource,
            wgslSource,
            Guid.Parse(contract.AssetId),
            Guid.Parse(entries[0].AssetId),
            Guid.Parse(entries[1].AssetId),
            Guid.Parse(programs.Single().AssetId),
            Guid.Parse(surface.AssetId),
            surface.LayoutVersion,
            parameters ?? surface.Parameters);
    }
}
