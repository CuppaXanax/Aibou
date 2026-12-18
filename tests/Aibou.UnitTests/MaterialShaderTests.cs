using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Materials;
using Aibou.Content.Serialization;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Materials;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class MaterialShaderTests
{
    [Fact]
    public void ShaderArchive_ReplaysFlattenedWgslWithoutSourceOrFallback()
    {
        using var device = new WebGpuRhiDevice(new WebGpuRhiOptions { Bridge = new NullWebGpuBridge() });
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
        var vertex = new ShaderCompileRequest("UI", BuiltInShaders.UiOverlayWgsl, "UiVS", ShaderStage.Vertex,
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
    public void ShaderArchive_VerificationAggregatesMissingVariantsWithoutCompilerFallback()
    {
        var compiler = new PrecompiledWgslShaderCompiler();
        var capture = ShaderVariantArchive.Capture("wgsl", compiler);
        var present = new ShaderCompileRequest("present", "@vertex fn Main() {}", "Main", ShaderStage.Vertex);
        capture.Compile(present);
        var archive = ShaderVariantArchive.OpenForVerification("wgsl", capture.ToArray());
        var missing = present with { Name = "missing", Source = "@vertex fn Other() {}", EntryPoint = "Other" };

        Assert.NotEmpty(archive.Compile(present).Bytecode);
        Assert.Empty(archive.Compile(missing).Bytecode);
        Assert.Empty(archive.Compile(missing).Bytecode);
        var missingAlso = present with { Name = "missing-also", Source = "@vertex fn Another() {}", EntryPoint = "Another" };
        Assert.Empty(archive.Compile(missingAlso).Bytecode);
        Assert.Equal(2, archive.MissingVariants.Count);
        string identity = archive.MissingVariants.Single(value => value.Contains("source:missing:", StringComparison.Ordinal));
        string secondIdentity = archive.MissingVariants.Single(value => value.Contains("source:missing-also:", StringComparison.Ordinal));
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(archive.ThrowIfMissingVariants);
        Assert.Contains(identity, error.Message, StringComparison.Ordinal);
        Assert.Contains(secondIdentity, error.Message, StringComparison.Ordinal);
        Assert.Contains("ShaderSet", error.Message, StringComparison.Ordinal);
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
    public void BinaryMaterial_RoundTripsNamedParametersInVersionOne()
    {
        var material = new AibouMaterial
        {
            Name = "Named",
            ShadingModel = MaterialShadingModel.MToon,
            ShaderTemplate = "Aibou/MToon",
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

        Assert.Equal((ushort)1, AibouBinaryCodec.CurrentSchemaVersion);
        Assert.Equal(material.Name, copy.Name);
        Assert.Equal(material.ShadingModel, copy.ShadingModel);
        Assert.Equal(material.ShaderTemplate, copy.ShaderTemplate);
        Assert.Equal(material.BlendMode, copy.BlendMode);
        Assert.Equal(material.CullMode, copy.CullMode);
        Assert.Equal(material.DoubleSided, copy.DoubleSided);
        Assert.Equal(material.AlphaCutoff, copy.AlphaCutoff);
        Assert.Equal(material.FeatureOverrides, copy.FeatureOverrides);
        Assert.Equal(3.5f, copy.GetScalar("custom"));
        Assert.Equal(new Vector4(0.2f, 0.4f, 0.6f, 1f), copy.GetVector("tint"));
        Assert.Equal(17u, copy.GetTexture("mask").Id);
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
        using var device = new CountingFakeRhiDevice();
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
        using var device = new CountingFakeRhiDevice();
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
        using var device = new CountingFakeRhiDevice();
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
        using var device = new CountingFakeRhiDevice();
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
        using var device = new CountingFakeRhiDevice();
        var lib = new ShaderLibrary(device, new FakeShaderCompiler(), graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var mat = new MaterialInstance(new MaterialTemplate("hair", lib.FindByName(ShaderLibrary.MToonTemplateName)!, ShadingModelId.MToon),
            renderState: RenderStateKey.Create(RhiCullMode.None, RhiBlendMode.AlphaBlend,
                RhiDepthMode.ReadWriteLessEqual, colorWrite: false));
        mat.Params.BaseColor.W = 0.75f;
        mat.ConfigureHairMask();
        Assert.Equal(RhiCullMode.None, mat.RenderState.CullMode);
        Assert.Equal(RhiBlendMode.AlphaBlend, mat.RenderState.BlendMode);
        Assert.False(mat.RenderState.ColorWriteEnabled);
        Assert.Equal((byte)0x80, mat.RenderState.ToStencilDesc().WriteMask);
        Assert.Equal((byte)0x80, mat.StencilRef);
        mat.ConfigureEyesThroughHair(throughHairAlpha: 0.35f);
        Assert.Equal(RhiCullMode.None, mat.RenderState.CullMode);
        Assert.Equal(RhiBlendMode.AlphaBlend, mat.RenderState.BlendMode);
        Assert.Equal((byte)0x80, mat.RenderState.ToStencilDesc().ReadMask);
        Assert.Equal(0.75f, mat.Params.BaseColor.W);
        Assert.Equal(0.35f, mat.ThroughHairAlpha);
        Assert.NotEqual(0u, mat.DrawFlags & (uint)MaterialDrawFlags.EyesThroughHairOverlay);
        Assert.Equal(0.15f, mat.MaxHairShadowDistance);
    }

    private sealed class CountingFakeRhiDevice : IRhiDevice
    {
        private uint _nextPipeline = 1;
        public RhiTextureDesc LastTextureDesc { get; private set; }
        public List<(uint Width, uint Height, byte[] Pixels)> UploadedMips { get; } = [];
        public int GraphicsPipelineCreateCount { get; private set; }
        public int PipelineDestroyCount { get; private set; }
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

        public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc) => new(1);
        public void DestroyBuffer(RhiBufferHandle handle) { }
        public void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged { }
        public RhiTextureHandle CreateTexture(in RhiTextureDesc desc)
        {
            LastTextureDesc = desc;
            return new(1);
        }
        public void DestroyTexture(RhiTextureHandle handle) { }
        public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) { }
        public void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel)
        {
            Assert.Equal((uint)UploadedMips.Count, mipLevel);
            UploadedMips.Add((width, height, rgbaPixels.ToArray()));
        }
        public RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc)
        {
            GraphicsPipelineCreateCount++;
            return new RhiPipelineHandle(_nextPipeline++);
        }
        public RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc) => new(_nextPipeline++);
        public void DestroyPipeline(RhiPipelineHandle handle) => PipelineDestroyCount++;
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

    private sealed class FakeShaderCompiler : IShaderCompiler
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
        var state = RenderStateKey.Create(RhiCullMode.Back, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual);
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
        using var device = new CountingFakeRhiDevice();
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
            mat.SetTexture((MaterialTextureSlot)i, new RhiTextureHandle((uint)i + 1), (uint)i + 10);
        }

        Assert.Equal(14u, mat.Params.RampTex);
        Assert.Equal(15u, mat.Params.IlmTex);
        Assert.Equal(16u, mat.Params.SdfFaceTex);
        Assert.Equal(17u, mat.Params.CustomTex0);
        Assert.Equal(new RhiTextureHandle(8), mat.Custom0Texture);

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
        RenderStateKey test = RenderStateKey.CreateStencilTest(RhiCompareFunc.NotEqual, 0x0F);
        Assert.Equal((byte)0x0F, write.ToStencilDesc().WriteMask);
        Assert.Equal(RhiStencilOp.Replace, write.ToStencilDesc().PassOp);
        Assert.Equal((byte)0x0F, test.ToStencilDesc().ReadMask);
        Assert.Equal(RhiCompareFunc.NotEqual, test.ToStencilDesc().Compare);
        Assert.NotEqual(test, RenderStateKey.CreateStencilTest(RhiCompareFunc.NotEqual, 0xF0));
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
        using var device = new CountingFakeRhiDevice();
        var compiler = new FakeShaderCompiler();
        var shaderLib = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        var registry = new MaterialRegistry(shaderLib);

        var legacyPbr = new AibouMaterial
        { Name = "LegacyPbr", ShadingModel = MaterialShadingModel.PbrMetallicRoughness, AlphaCutoff = 0.5f, CullMode = null, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.8f, 0.2f, 0.1f, 1f), [MaterialParameterNames.Emissive] = new Vector4(0.5f, 0.25f, 0f, 0f) } };

        MaterialInstance inst = registry.Resolve(new Aibou.Content.AssetHandle<AibouMaterial>(1), legacyPbr);
        Assert.Equal(ShadingModelId.Pbr, inst.Template.ShadingModel);
        Assert.Equal(RhiCullMode.None, inst.RenderState.CullMode);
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
        Assert.Equal(RhiCullMode.Back, unlitInst.RenderState.CullMode);
    }

    [Fact]
    public void PipelineVariantCache_SecondLookupDoesNotCreate()
    {
        using var device = new CountingFakeRhiDevice();
        var compiler = new FakeShaderCompiler();
        var lib = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        ShaderAsset std = lib.FindByName(ShaderLibrary.StandardTemplateName)!;

        var key = new PipelineVariantKey(
            std.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            RenderStateKey.Create(RhiCullMode.None, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual),
            ShaderPermutationKey.Normalize(ShaderFeatureFlags.None, ShadingModelId.Pbr, std.SupportedFeatures, ShaderPassId.ForwardMain));

        RhiPipelineHandle first = lib.Pipelines.Get(in key);
        RhiPipelineHandle second = lib.Pipelines.Get(in key);

        Assert.Equal(first, second);
        Assert.Equal(1, device.GraphicsPipelineCreateCount);
        Assert.Equal(1, lib.Pipelines.MissCount);
    }

    [Fact]
    public void PipelineVariantCache_SteadyStateLookup_ZeroAlloc()
    {
        using var device = new CountingFakeRhiDevice();
        var compiler = new FakeShaderCompiler();
        var lib = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        ShaderAsset std = lib.FindByName(ShaderLibrary.StandardTemplateName)!;

        var key = new PipelineVariantKey(
            std.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            RenderStateKey.Create(RhiCullMode.Back, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual),
            ShaderPermutationKey.Normalize(ShaderFeatureFlags.Skinned, ShadingModelId.Pbr, std.SupportedFeatures, ShaderPassId.ForwardMain));

        _ = lib.Pipelines.Get(in key);

        AllocationGate.AssertZeroAllocation(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                RhiPipelineHandle h = lib.Pipelines.Get(in key);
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
        using var device = new CountingFakeRhiDevice();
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
        using var device = new CountingFakeRhiDevice();
        var compiler = new FakeShaderCompiler();
        var lib = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
        ShaderAsset std = lib.FindByName(ShaderLibrary.StandardTemplateName)!;

        var key = new PipelineVariantKey(
            std.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            RenderStateKey.Create(RhiCullMode.None, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual),
            ShaderPermutationKey.Normalize(ShaderFeatureFlags.None, ShadingModelId.Pbr, std.SupportedFeatures, ShaderPassId.ForwardMain));

        RhiPipelineHandle original = lib.Pipelines.Get(in key);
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
        using var webGpu = new WebGpuRhiDevice(new WebGpuRhiOptions());
        IRhiDevice rhi = webGpu;
        Assert.Equal(0, rhi.Capabilities.MeshShaderTier);
        var desc = new RhiMeshPipelineDesc { MeshShaderBytecode = new byte[] { 1, 2, 3, 4 } };
        Assert.Throws<NotSupportedException>(() => rhi.CreateMeshPipeline(desc));
    }

    [Fact]
    public void RegisterShaderGraph_MaterialTemplateExposesGraphParameters()
    {
        using var device = new CountingFakeRhiDevice();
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
        Assert.NotNull(asset.SurfaceHlslPath);
        Assert.True(lib.SourceProvider.TryReadSource(asset.SurfaceHlslPath!, out _));
        Assert.False(lib.SourceProvider.TryReadSource(asset.SurfaceWgslPath!, out _));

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
            var virtualIncludes = new Dictionary<string, string>(StringComparer.Ordinal) { ["AibouSurface"] = surface };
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
        using var device = new WebGpuRhiDevice(new WebGpuRhiOptions { Bridge = new NullWebGpuBridge() });
        var compiler = new PrecompiledWgslShaderCompiler();

        var stripped = new ShaderLibrary(device, compiler, extraProvider: null, includeBuiltInShaders: false, graphEmitter: new WgslGraphEmitter());
        Assert.Null(stripped.BuiltInSources);
        Assert.False(stripped.SourceProvider.TryReadSource(BuiltInShaders.PostProcessHlslPath, out _));
        Assert.Null(stripped.GetAsset(1));

        var withBuiltIns = new ShaderLibrary(device, compiler, graphEmitter: new WgslGraphEmitter());
        ShaderAsset webStandard = withBuiltIns.FindByName(ShaderLibrary.StandardTemplateName)!;
        Assert.True(withBuiltIns.SourceProvider.TryReadSource(webStandard.SurfaceWgslPath!, out _));
        Assert.False(withBuiltIns.SourceProvider.TryReadSource(webStandard.SurfaceHlslPath!, out _));
        Assert.NotNull(withBuiltIns.BuiltInSources);
        Assert.True(withBuiltIns.SourceProvider.TryReadSource(BuiltInShaders.PostProcessHlslPath, out _));
        Assert.True(withBuiltIns.SourceProvider.Remove(withBuiltIns.BuiltInSources!));
        Assert.False(withBuiltIns.SourceProvider.TryReadSource(BuiltInShaders.PostProcessHlslPath, out _));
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
}
