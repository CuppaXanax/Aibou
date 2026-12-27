using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Platform.Web;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class MultiViewAndWebGpuTests
{
    [Fact]
    public void WebGpuDeviceRequiresExplicitBridge()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new WebGpuRHIDevice(new WebGpuRHIOptions()));
        Assert.Contains("WebGpuRHIOptions.Bridge", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CameraMath_CreateObliqueProjection_MapsClipPlaneToNdcZeroAndClipsPointsBehind()
    {
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 16f / 9f, 0.1f, 100f);

        // View-space oblique clip plane facing the camera (+Z normal in RH view space) at z = -5
        // Plane equation: dot(N, P) + d = 0 => 0*x + 0*y + 1*z + 5 = 0 => z = -5
        Vector3 n = Vector3.Normalize(new Vector3(0.25f, -0.15f, 1.0f));
        var pointOnPlane = new Vector3(0f, 0f, -5.0f);
        float d = -Vector3.Dot(n, pointOnPlane);
        var planeView = new Vector4(n, d);

        Matrix4x4 oblique = CameraMath.CreateObliqueProjection(in proj, planeView);

        // Multiple points ON the plane must map to NDC z ≈ 0
        Vector3 tangent1 = Vector3.Normalize(Vector3.Cross(n, Vector3.UnitY));
        Vector3 tangent2 = Vector3.Normalize(Vector3.Cross(n, tangent1));
        for (int i = -2; i <= 2; i++)
        {
            Vector3 p = pointOnPlane + tangent1 * (i * 0.6f) + tangent2 * (i * 0.3f);
            Vector4 clip = Vector4.Transform(new Vector4(p, 1f), oblique);
            float ndcZ = clip.Z / clip.W;
            Assert.InRange(ndcZ, -1e-4f, 1e-4f);
        }

        // Points between camera and the oblique near clip plane (in +n direction toward camera) have NDC z < 0 (clipped)
        Vector3 behindPortal = pointOnPlane + n * 1.5f;
        Vector4 behindClip = Vector4.Transform(new Vector4(behindPortal, 1f), oblique);
        Assert.True(behindClip.Z / behindClip.W < 0f);

        // Points beyond the portal plane (in -n direction into the visible portal room) have NDC z > 0 (visible)
        Vector3 beyondPortal = pointOnPlane - n * 2.0f;
        Vector4 beyondClip = Vector4.Transform(new Vector4(beyondPortal, 1f), oblique);
        Assert.True(beyondClip.Z / beyondClip.W > 0f);
    }

    [Fact]
    public void RenderScene_ThousandSpawnDespawnCycles_ReturnsToBaselineAndRejectsStaleHandles()
    {
        var scene = new RenderScene(maxInstances: 64);
        var mesh = new AssetHandle<AibouMesh>(1, 1);
        var mat = new AssetHandle<AibouMaterial>(1, 1);

        // Baseline persistent instance
        uint baselineId = scene.AddInstance(mesh, mat, Matrix4x4.Identity);
        Assert.Equal(1, scene.ActiveInstanceCount);

        for (int cycle = 0; cycle < 1000; cycle++)
        {
            uint tempId = scene.AddInstance(mesh, mat, Matrix4x4.CreateTranslation(cycle, 0, 0));
            Assert.Equal(2, scene.ActiveInstanceCount);
            Assert.True(scene.TryGetInstance(tempId, out _));
            Assert.True(scene.RemoveInstance(tempId));
            Assert.Equal(1, scene.ActiveInstanceCount);

            // Stale handle must be rejected immediately and even after slot reuse
            Assert.False(scene.RemoveInstance(tempId));
            Assert.False(scene.TryGetInstance(tempId, out _));
            Assert.False(scene.UpdateTransform(tempId, Matrix4x4.Identity));
        }

        Assert.Equal(1, scene.ActiveInstanceCount);
        Assert.True(scene.TryGetInstance(baselineId, out _));
    }

    [Fact]
    public void WebGpuCommandList_DeferredRenderPassDynamicRingStencilAndTextureBindings_EncodeAndDecodeCleanly()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RHIFormat.R8G8B8A8_UNorm };
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 320,
            InitialHeight = 180,
            Bridge = bridge
        });

        Assert.Equal(RHIFormat.R8G8B8A8_UNorm, device.BackBufferFormat);

        var depthTex = device.CreateTexture(new RHITextureDesc(320, 180, RHIFormat.D24_UNorm_S8_UInt, RHITextureUsage.DepthStencil));
        var sampleTex = device.CreateTexture(new RHITextureDesc(64, 64, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.ShaderResource));

        device.BeginFrame();
        var cmd = device.AcquireCommandList(RHIQueueType.Graphics);

        cmd.SetRenderTargets([device.GetBackBufferTexture()], depthTex);
        cmd.ClearRenderTarget(device.GetBackBufferTexture(), Color4.CornflowerBlue);
        cmd.ClearDepthStencil(depthTex, 1.0f, 0);
        cmd.SetStencilReference(1);
        cmd.SetTexture(0, sampleTex);

        Span<uint> constants1 = [1u, 2u, 3u, 4u];
        Span<uint> constants2 = [5u, 6u, 7u, 8u];
        cmd.SetRootConstants(0, constants1);
        cmd.DrawInstanced(3);

        cmd.SetStencilReference(2);
        cmd.SetRootConstants(0, constants2);
        cmd.DrawInstanced(3);

        device.Submit(cmd);
        device.Present();

        Assert.Equal(1, bridge.SubmittedCommandStreams);
        Assert.True(bridge.LastCommandStreamBytes > 0);
        Assert.Equal(1, bridge.RecordedRenderPasses); // Deferred BeginRenderPass folded both clears into 1 pass
        Assert.Equal(1, bridge.RecordedColorClears);
        Assert.Equal(1, bridge.RecordedDepthStencilClears);
        Assert.Equal(2, bridge.RecordedDrawCalls);
        Assert.Equal(2, bridge.RecordedStencilRefs);
        Assert.Equal(2u, bridge.LastStencilRef);
        Assert.Equal(1, bridge.RecordedTextureBinds);
        Assert.Equal(sampleTex.Value, bridge.LastBoundTextureHandle);
        Assert.Equal(2, bridge.RecordedRootConstantCalls);
        Assert.Equal(256u, bridge.LastRootConstantRingOffset); // 256-byte aligned dynamic-offset ring slot 1
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void PrecompiledWgslShaderCompiler_AndRendererSubsystem_RunOnWebGpuAtZeroSteadyStateAllocations()
    {
        var compiler = new PrecompiledWgslShaderCompiler();

        // Verify WGSL twins exist and preserve entry-point & feature parity with HLSL BuiltInShaders
        var mainResult = compiler.Compile(new ShaderCompileRequest("AibouMainVS", ShaderGraphTestEmitters.WgslSources.MainScene, "VSMain", ShaderStage.Vertex));
        var postResult = compiler.Compile(new ShaderCompileRequest("AibouPostPS", BuiltInShaders.PostProcessWgsl, "PSPost", ShaderStage.Pixel));
        string mainWgsl = Encoding.UTF8.GetString(mainResult.Bytecode);
        string postWgsl = Encoding.UTF8.GetString(postResult.Bytecode);
        Assert.Contains("fn MainVS", mainWgsl);
        Assert.Contains("fn MainPS", mainWgsl);
        Assert.Contains("LocalLights", mainWgsl);
        Assert.Contains("fn PostVS", postWgsl);
        Assert.Contains("fn PostPS", postWgsl);

        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RHIFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 320;
                o.Height = 180;
            })
            .UseWebGpuRHI(o =>
            {
                o.InitialWidth = 320;
                o.InitialHeight = 180;
                o.Bridge = bridge;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 320;
                o.Height = 180;
            })
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        // Post pipeline must target IRHIDevice.BackBufferFormat (B8 fix)
        Assert.NotNull(bridge.LastGraphicsPipelineDesc);
        Assert.Equal(RHIFormat.R8G8B8A8_UNorm, bridge.LastGraphicsPipelineDesc!.ColorTargetFormats[0]);

        var mesh = content.RegisterMesh(new AibouMesh
        {
            Name = "UnitTri",
            Vertices =
            [
                new AibouVertex { Position = new(-0.5f, -0.5f, 0f), Normal = Vector3.UnitZ },
                new AibouVertex { Position = new(0.5f, -0.5f, 0f), Normal = Vector3.UnitZ },
                new AibouVertex { Position = new(0f, 0.5f, 0f), Normal = Vector3.UnitZ },
            ],
            Indices = [0, 1, 2],
            Bounds = new BoundingBox(new(-0.5f, -0.5f, 0f), new(0.5f, 0.5f, 0f))
        });
        var mat = content.RegisterMaterial(new AibouMaterial { Name = "White", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });
        renderer.Scene.AddInstance(mesh, mat, Matrix4x4.Identity);

        // Steady-state zero-allocation verification
        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1), warmupFrames: 15, measuredFrames: 30);
        Assert.True(bridge.RecordedDrawCalls >= 30);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void SceneDrawDispatcher_Batches100IdenticalStaticInstances_IntoSingleDrawIndexedInstancedAtZeroAlloc()
    {
        var bridge = new InstancingRecordingWebGpuBridge { PreferredCanvasFormat = RHIFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 320;
                o.Height = 180;
            })
            .UseWebGpuRHI(o =>
            {
                o.InitialWidth = 320;
                o.InitialHeight = 180;
                o.Bridge = bridge;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 320;
                o.Height = 180;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableBloom = false;
                o.EnableDepthPrePass = false;
                o.EnableFxaa = false;
            })
            .Build();

        host.Start();
        Assert.False(bridge.CreatedSkyPipeline);
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        var mesh = content.RegisterMesh(new AibouMesh
        {
            Name = "UnitCubeTri",
            Vertices =
            [
                new AibouVertex { Position = new(-0.5f, -0.5f, 0f), Normal = Vector3.UnitZ },
                new AibouVertex { Position = new(0.5f, -0.5f, 0f), Normal = Vector3.UnitZ },
                new AibouVertex { Position = new(0f, 0.5f, 0f), Normal = Vector3.UnitZ },
            ],
            Indices = [0, 1, 2],
            Bounds = new BoundingBox(new(-0.5f, -0.5f, 0f), new(0.5f, 0.5f, 0f))
        });
        var mat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "InstancedMat",
            Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One }
        });

        // Position camera so all 100 instances are inside the frustum
        renderer.Scene.Camera.Position = new Vector3(0f, 0f, 20f);
        renderer.Scene.Camera.Target = Vector3.Zero;
        for (int i = 0; i < 100; i++)
        {
            float x = ((i % 10) - 4.5f) * 0.5f;
            float y = ((i / 10) - 4.5f) * 0.5f;
            renderer.Scene.AddInstance(mesh, mat, Matrix4x4.CreateTranslation(x, y, 0f));
        }

        bridge.ResetFrameCounters();
        host.RunFrames(1);

        // 4 directional shadow cascades + 1 main view pass = at most 5 batched DrawIndexedInstanced calls (never 100+!)
        // and the main geometry pass must issue a single DrawIndexedInstanced(3, 100, ...) call.
        Assert.InRange(bridge.IndexedDrawCallsThisFrame, 1, 5);
        Assert.Equal(100u, bridge.MaxIndexedInstanceCountThisFrame);
        Assert.Equal(3u, bridge.LastIndexedIndexCount);

        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1), warmupFrames: 15, measuredFrames: 30);
    }

    private sealed class InstancingRecordingWebGpuBridge : IWebGpuNativeBridge
    {
        private readonly NullWebGpuBridge _inner = new();
        public string AdapterName => _inner.AdapterName;
        public bool IsSoftwareAdapter => _inner.IsSoftwareAdapter;
        public RHIFormat PreferredCanvasFormat
        {
            get => _inner.PreferredCanvasFormat;
            set => _inner.PreferredCanvasFormat = value;
        }
        public int IndexedDrawCallsThisFrame { get; private set; }
        public uint MaxIndexedInstanceCountThisFrame { get; private set; }
        public uint LastIndexedIndexCount { get; private set; }

        public void ResetFrameCounters()
        {
            IndexedDrawCallsThisFrame = 0;
            MaxIndexedInstanceCountThisFrame = 0;
            LastIndexedIndexCount = 0;
        }

        public void CreateBuffer(uint handle, in RHIBufferDesc desc) => _inner.CreateBuffer(handle, in desc);
        public void DestroyBuffer(uint handle) => _inner.DestroyBuffer(handle);
        public void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes) => _inner.WriteBuffer(handle, data, dstOffsetBytes);
        public void CreateTexture(uint handle, in RHITextureDesc desc) => _inner.CreateTexture(handle, in desc);
        public void DestroyTexture(uint handle) => _inner.DestroyTexture(handle);
        public void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) => _inner.WriteTexture2D(handle, rgbaPixels, width, height);
        public void WriteTextureRegion2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) => _inner.WriteTextureRegion2D(handle, rgbaPixels, x, y, width, height, sourceRowStrideBytes);
        public void WriteTextureMip(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) => _inner.WriteTextureMip(handle, rgbaPixels, width, height, mipLevel);
        public bool CreatedSkyPipeline { get; private set; }

        public void CreateGraphicsPipeline(uint handle, RHIGraphicsPipelineDesc desc)
        {
            CreatedSkyPipeline |= desc.PixelEntryPoint == "SkyPS";
            _inner.CreateGraphicsPipeline(handle, desc);
        }
        public void CreateComputePipeline(uint handle, RHIComputePipelineDesc desc) => _inner.CreateComputePipeline(handle, desc);
        public void DestroyPipeline(uint handle) => _inner.DestroyPipeline(handle);
        public void ConfigureSurface(string canvasId, uint width, uint height) => _inner.ConfigureSurface(canvasId, width, height);
        public void BeginFrame() => _inner.BeginFrame();
        public void SubmitAndPresent() => _inner.SubmitAndPresent();
        public void Dispose() => _inner.Dispose();

        public void SubmitCommandStream(ReadOnlySpan<byte> commandStream)
        {
            _inner.SubmitCommandStream(commandStream);
            int pos = 0;
            while (pos < commandStream.Length)
            {
                var op = (WebGpuCommandOpcode)commandStream[pos++];
                switch (op)
                {
                    case WebGpuCommandOpcode.BeginRenderPass:
                        {
                            byte colorCount = commandStream[pos++];
                            for (int i = 0; i < colorCount; i++)
                            {
                                pos += 4;
                                if (commandStream[pos++] != 0)
                                {
                                    pos += 16;
                                }
                            }
                            uint depthHandle = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos, 4));
                            pos += 4;
                            if (depthHandle != 0 && commandStream[pos++] != 0)
                            {
                                pos += 5;
                            }

                            break;
                        }
                    case WebGpuCommandOpcode.EndRenderPass:
                        break;
                    case WebGpuCommandOpcode.SetViewport:
                        pos += 24;
                        break;
                    case WebGpuCommandOpcode.SetScissor:
                        pos += 16;
                        break;
                    case WebGpuCommandOpcode.SetPipeline:
                    case WebGpuCommandOpcode.SetStencilReference:
                        pos += 4;
                        break;
                    case WebGpuCommandOpcode.SetRootConstants:
                    case WebGpuCommandOpcode.DrawIndexedIndirect:
                    case WebGpuCommandOpcode.DrawIndirect:
                    case WebGpuCommandOpcode.Dispatch:
                        pos += 12;
                        break;
                    case WebGpuCommandOpcode.SetConstantBuffer:
                    case WebGpuCommandOpcode.SetShaderResourceBuffer:
                    case WebGpuCommandOpcode.SetUnorderedAccessBuffer:
                    case WebGpuCommandOpcode.SetVertexBuffer:
                    case WebGpuCommandOpcode.DrawInstanced:
                    case WebGpuCommandOpcode.SetBlendConstant:
                        pos += 16;
                        break;
                    case WebGpuCommandOpcode.SetTexture:
                    case WebGpuCommandOpcode.CopyTexture:
                        pos += 8;
                        break;
                    case WebGpuCommandOpcode.SetIndexBuffer:
                        pos += 9;
                        break;
                    case WebGpuCommandOpcode.DrawIndexedInstanced:
                        {
                            uint indexCount = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos, 4));
                            uint instanceCount = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos + 4, 4));
                            IndexedDrawCallsThisFrame++;
                            LastIndexedIndexCount = indexCount;
                            if (instanceCount > MaxIndexedInstanceCountThisFrame)
                            {
                                MaxIndexedInstanceCountThisFrame = instanceCount;
                            }

                            pos += 20;
                            break;
                        }
                    case WebGpuCommandOpcode.CopyBuffer:
                    case WebGpuCommandOpcode.CopyTextureRegion:
                        pos += 32;
                        break;
                    default:
                        throw new InvalidOperationException($"Unexpected opcode: {op}");
                }
            }
        }
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void OptionalPostEffects_RunOnWebGpuWithoutFrameAllocations()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RHIFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 128;
                o.Height = 128;
            })
            .UseWebGpuRHI(o =>
            {
                o.InitialWidth = 128;
                o.InitialHeight = 128;
                o.Bridge = bridge;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 128;
                o.Height = 128;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableBloom = true;
                o.EnableRetroPost = true;
                o.EnableFxaa = true;
            })
            .Build();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.RetroDitherLevels = 31f;
        renderer.Scene.RetroFeedbackStrength = 0.25f;
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "BloomPass");
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "RetroPostPass");
        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1), warmupFrames: 15, measuredFrames: 20);
        Assert.True(bridge.RecordedDrawCalls > 20);
    }

    [Fact]
    public void WebGpuJs_FormatMap_MatchesRHIFormatEnumOneToOne()
    {
        string? dir = AppContext.BaseDirectory;
        string? jsPath = null;
        while (!string.IsNullOrEmpty(dir))
        {
            string candidate = Path.Combine(dir, "src", "graphics", "Aibou.RHI.WebGpu", "wwwroot", "formats.js");
            if (File.Exists(candidate))
            {
                jsPath = candidate;
                break;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }

        Assert.NotNull(jsPath);
        string js = File.ReadAllText(jsPath!);

        var blockMatch = Regex.Match(js, @"const\s+FORMAT_MAP\s*=\s*\{(?<body>[\s\S]*?)\};");
        Assert.True(blockMatch.Success, "FORMAT_MAP block not found in formats.js");

        var actual = new Dictionary<int, string>();
        foreach (Match m in Regex.Matches(blockMatch.Groups["body"].Value, @"(\d+)\s*:\s*(null|'[^']+')"))
        {
            int key = int.Parse(m.Groups[1].Value);
            string val = m.Groups[2].Value.Trim('\'');
            actual[key] = val;
        }

        var expected = new Dictionary<RHIFormat, string>
        {
            [RHIFormat.Unknown] = "null",
            [RHIFormat.R8G8B8A8_UNorm] = "rgba8unorm",
            [RHIFormat.R8G8B8A8_UNorm_Srgb] = "rgba8unorm-srgb",
            [RHIFormat.B8G8R8A8_UNorm] = "bgra8unorm",
            [RHIFormat.R16G16B16A16_Float] = "rgba16float",
            [RHIFormat.R16G16_Float] = "rg16float",
            [RHIFormat.R32G32B32A32_Float] = "rgba32float",
            [RHIFormat.R32_Float] = "r32float",
            [RHIFormat.D32_Float] = "depth32float",
            [RHIFormat.D24_UNorm_S8_UInt] = "depth24plus-stencil8",
            [RHIFormat.R16_UInt] = "r16uint",
            [RHIFormat.R32_UInt] = "r32uint",
            [RHIFormat.R8_UNorm] = "r8unorm",
            [RHIFormat.R8_UInt] = "r8uint",
            [RHIFormat.D16_UNorm] = "depth16unorm",
            [RHIFormat.BC4_UNorm] = "bc4-r-unorm",
            [RHIFormat.BC5_UNorm] = "bc5-rg-unorm",
            [RHIFormat.BC7_UNorm] = "bc7-rgba-unorm",
            [RHIFormat.BC7_UNorm_Srgb] = "bc7-rgba-unorm-srgb",
            [RHIFormat.ETC2_R8G8B8A8_UNorm] = "etc2-rgba8unorm",
            [RHIFormat.ASTC_4x4_UNorm] = "astc-4x4-unorm",
            [RHIFormat.R10G10B10A2_UNorm] = "rgb10a2unorm",
        };

        var allEnumValues = Enum.GetValues<RHIFormat>();
        Assert.Equal(allEnumValues.Length, actual.Count);
        foreach (RHIFormat fmt in allEnumValues)
        {
            int id = (int)fmt;
            Assert.True(actual.TryGetValue(id, out string? jsFormat), $"Missing FORMAT_MAP entry for RHIFormat.{fmt} ({id})");
            Assert.Equal(expected[fmt], jsFormat);
        }
    }

    [Fact]
    public void WebGpuRHIDevice_ReportsBridgeBcCompressionCapability()
    {
        var bridge = new NullWebGpuBridge { SupportsTextureCompressionBc = true };
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = bridge });

        Assert.True(device.Capabilities.SupportsTextureCompressionBc);
    }

    [Fact]
    public void WebGpuCommandList_EncodesCopyTexture_And_CopyTextureRegion()
    {
        var bridge = new NullWebGpuBridge();
        using var dev = new WebGpuRHIDevice(new WebGpuRHIOptions { InitialWidth = 32, InitialHeight = 32, Bridge = bridge });
        var src = dev.CreateTexture(new RHITextureDesc(16, 16, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.ShaderResource));
        var dst = dev.CreateTexture(new RHITextureDesc(16, 16, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget));
        dev.BeginFrame();
        var cmd = dev.AcquireCommandList(RHIQueueType.Graphics);
        cmd.CopyTexture(dst, src);
        cmd.CopyTextureRegion(dst, 4, 4, src, 0, 0, 8, 8);
        dev.Submit(cmd);
        Assert.Equal(2, bridge.RecordedCopies);
    }

    [Fact]
    public void WebGpuRHIDevice_ReportsPreviousFrameUploadBytes()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        var buffer = device.CreateBuffer(new RHIBufferDesc(64, RHIBufferUsage.Constant, RHIHeapType.Upload));
        var texture = device.CreateTexture(new RHITextureDesc(1, 1, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.ShaderResource));
        device.BeginFrame();
        device.UploadBufferData<uint>(buffer, [1u, 2u]);
        device.UploadTexture2D(texture, [1, 2, 3, 4], 1, 1);
        device.UploadTextureMip(texture, [5, 6, 7, 8], 1, 1, 0);
        var commandList = device.AcquireCommandList();
        commandList.BeginProfileScope("Pass");
        commandList.EndProfileScope();

        device.BeginFrame();
        Assert.Equal(16UL, device.LastFrameUploadBytes);
        Assert.True(device.GetLastGpuPassTimings().IsEmpty);
        device.BeginFrame();
        Assert.Equal(0UL, device.LastFrameUploadBytes);
    }

    [Fact]
    public void WebGpuRHIDevice_UploadBufferData_CoalescesDirtyWritesPerBufferUntilSubmit()
    {
        var bridge = new NullWebGpuBridge();
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 320,
            InitialHeight = 180,
            Bridge = bridge
        });

        var buf = device.CreateBuffer(new RHIBufferDesc(4096, RHIBufferUsage.Constant, RHIHeapType.Upload));
        device.BeginFrame();
        var cmd = device.AcquireCommandList(RHIQueueType.Graphics);

        Span<uint> chunk = [1u, 2u, 3u, 4u];
        device.UploadBufferData<uint>(buf, chunk, 0);
        device.UploadBufferData<uint>(buf, chunk, 256);
        device.UploadBufferData<uint>(buf, chunk, 512);
        device.UploadBufferData<uint>(buf, chunk, 768);

        Assert.Equal(0, bridge.BufferWrites);

        device.Submit(cmd);
        Assert.Equal(1, bridge.BufferWrites);
    }

    [Fact]
    public void WebGpuCommandList_SetBlendConstant_AndExplicitLayoutsAndBindings_RoundTrip()
    {
        var bridge = new NullWebGpuBridge();
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 320,
            InitialHeight = 180,
            Bridge = bridge
        });

        RHIBindGroupLayoutEntry[] bindings =
        [
            new(0, 0, RHIBindingKind.UniformBuffer, RHIBindingSampleType.None, RHIBindingVisibility.AllGraphics, HasDynamicOffset: true),
            new(1, 0, RHIBindingKind.Texture2D, RHIBindingSampleType.Float, RHIBindingVisibility.Fragment),
            new(1, 1, RHIBindingKind.Sampler, RHIBindingSampleType.None, RHIBindingVisibility.Fragment),
        ];

        RHIVertexElement[] customLayout =
        [
            new("POSITION", 0, RHIVertexFormat.Float3, 0, Location: 0),
            new("COLOR", 0, RHIVertexFormat.UNorm8x4, 12, Location: 1),
            new("TEXCOORD", 0, RHIVertexFormat.UNorm16x2, 16, Location: 2),
        ];

        RHIPipelineHandle pso = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = Encoding.UTF8.GetBytes("/* wgsl */"),
            PixelShaderBytecode = Encoding.UTF8.GetBytes("/* wgsl */"),
            VertexLayout = customLayout,
            VertexStrideBytes = 20,
            ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm],
            BlendState = RHIBlendDesc.ConstantAlpha,
            Bindings = bindings,
            DebugName = "Wave1CustomWebGpuPso"
        });

        Assert.True(pso.IsValid);
        Assert.NotNull(bridge.LastGraphicsPipelineDesc);
        Assert.Equal(20u, bridge.LastGraphicsPipelineDesc!.VertexStrideBytes);
        Assert.Equal(3, bridge.LastGraphicsPipelineDesc.VertexLayout.Length);
        Assert.Equal(RHIVertexFormat.UNorm8x4, bridge.LastGraphicsPipelineDesc.VertexLayout[1].Format);
        Assert.Equal(RHIVertexFormat.UNorm16x2, bridge.LastGraphicsPipelineDesc.VertexLayout[2].Format);
        Assert.Equal(RHIBlendDesc.ConstantAlpha, bridge.LastGraphicsPipelineDesc.BlendState);
        Assert.Equal(3, bridge.LastGraphicsPipelineDesc.Bindings!.Length);

        device.BeginFrame();
        var cmd = device.AcquireCommandList(RHIQueueType.Graphics);
        RHITextureHandle back = device.GetBackBufferTexture();
        cmd.SetRenderTargets([back], RHITextureHandle.Invalid);
        cmd.ClearRenderTarget(back, new Color4(0, 0, 0, 1));
        cmd.SetPipeline(pso);
        var expectedFactor = new Color4(0.25f, 0.5f, 0.75f, 0.5f);
        cmd.SetBlendConstant(expectedFactor);
        cmd.DrawIndexedInstanced(3, 1, 0, 0, 0);
        device.Submit(cmd);

        Assert.Equal(1, bridge.RecordedBlendConstants);
        Assert.Equal(expectedFactor, bridge.LastBlendConstant);
    }
}
