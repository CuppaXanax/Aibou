using System.Numerics;
using System.Runtime.Versioning;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Xunit;

[assembly: SupportedOSPlatform("windows10.0")]

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class D3D12RhiIntegrationTests
{
    [Fact]
    public void StandardMaterialDraw_UsesGpuHiZAndIndexedIndirectSubmission()
    {
        const uint size = 96;
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(options =>
            {
                options.InitialWidth = size;
                options.InitialHeight = size;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = size;
                options.Height = size;
                options.EnableDepthPrePass = true;
                options.EnableGpuSceneVisibility = true;
                options.EnableTemporalJitter = false;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.SunLight.CastsShadows = false;
        var mesh = content.RegisterMesh(new AibouMesh
        {
            Vertices =
            [
                new AibouVertex { Position = new(-0.6f, -0.6f, 0f), Normal = Vector3.UnitZ },
                new AibouVertex { Position = new(0.6f, -0.6f, 0f), Normal = Vector3.UnitZ },
                new AibouVertex { Position = new(0f, 0.6f, 0f), Normal = Vector3.UnitZ }
            ],
            Indices = [0, 1, 2]
        });
        var material = content.RegisterMaterial(new AibouMaterial { Name = "D3D12GpuVisibility" });
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);

        host.RunFrames(1);

        // 96px -> 48, 24, 12, 6, 3, 2, 1. Each fused dispatch writes two levels.
        Assert.Equal(4, renderer.GpuSceneHiZDispatchesLastFrame);
        Assert.Equal(1, renderer.GpuSceneIndirectDrawsLastFrame);
    }

    [Fact]
    public void D3D12RejectsAttachmentAndTlasCapacityOverflow()
    {
        using var device = new D3D12RhiDevice(new D3D12RhiOptions());
        Assert.Equal(8, device.Capabilities.MaxColorAttachments);
        Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = default,
            PixelShaderBytecode = default,
            ColorTargetFormats = new RhiFormat[9]
        }));
        Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateMeshPipeline(new RhiMeshPipelineDesc
        {
            MeshShaderBytecode = default,
            ColorTargetFormats = new RhiFormat[9]
        }));
        device.BeginFrame();
        var commands = device.AcquireCommandList();
        Assert.Throws<ArgumentOutOfRangeException>(() => commands.SetRenderTargets(new RhiTextureHandle[9]));
        if (device.Capabilities.SupportsRayTracing)
        {
            var tlas = device.CreateTopLevelAS(1);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                device.UpdateTopLevelAS(commands, tlas, new RhiRayTracingInstance[2]));
            device.DestroyAccelerationStructure(tlas);
        }
        device.Submit(commands);
        device.EndFrame();
    }

    [Fact]
    public void D3D12GeneratedLayouts_HitRootBudgetBoundaryAndReadBackConstants()
    {
        using var device = new D3D12RhiDevice(new D3D12RhiOptions());
        var compiler = new DxcShaderCompiler();

        RunCase(
            "InlineConstantBudgetBoundary",
            """
            cbuffer Constants : register(b0, space0)
            {
                uint4 Values[15];
                uint3 Tail;
            };
            RWTexture2D<uint> Output : register(u0, space0);
            [numthreads(1, 1, 1)]
            void CSMain() { Output[uint2(0, 0)] = Tail.z; }
            """,
            new RhiShaderLayout(
                new RhiShaderBinding(0, 0, RhiBindingKind.UniformBuffer, RhiBindingVisibility.Compute, Register: 0, Space: 0, ByteSize: 252),
                new RhiShaderBinding(0, 1, RhiBindingKind.StorageTexture2D, RhiBindingVisibility.Compute, Register: 0, Space: 0)),
            63,
            62,
            0xC001C0DEu);

        RunCase(
            "InlineConstantBudgetFallback",
            """
            cbuffer Constants : register(b0, space0)
            {
                uint4 Values[16];
            };
            RWTexture2D<uint> Output : register(u0, space0);
            [numthreads(1, 1, 1)]
            void CSMain() { Output[uint2(0, 0)] = Values[15].w; }
            """,
            new RhiShaderLayout(
                new RhiShaderBinding(0, 0, RhiBindingKind.UniformBuffer, RhiBindingVisibility.Compute, Register: 0, Space: 0, ByteSize: 256),
                new RhiShaderBinding(0, 1, RhiBindingKind.StorageTexture2D, RhiBindingVisibility.Compute, Register: 0, Space: 0)),
            64,
            63,
            0xC001C0DFu);

        void RunCase(
            string name,
            string source,
            RhiShaderLayout layout,
            int constantCount,
            int expectedValueIndex,
            uint expectedValue)
        {
            RhiPipelineHandle pipeline = default;
            RhiTextureHandle output = default;
            try
            {
                byte[] shader = compiler.Compile(new ShaderCompileRequest(name, source, "CSMain", ShaderStage.Compute)).Bytecode;
                pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
                {
                    ComputeShaderBytecode = shader,
                    ShaderLayout = layout
                });
                output = device.CreateTexture(new RhiTextureDesc(
                    1,
                    1,
                    RhiFormat.R32_UInt,
                    RhiTextureUsage.UnorderedAccess));

                uint[] values = new uint[constantCount];
                values[expectedValueIndex] = expectedValue;
                device.BeginFrame();
                var commands = device.AcquireCommandList(RhiQueueType.Compute);
                commands.SetPipeline(pipeline);
                Assert.Throws<ArgumentException>(() =>
                    commands.SetShaderTexture(0, 1, output));
                Assert.Throws<ArgumentException>(() =>
                    commands.SetShaderBuffer(0, 0, RhiBindingKind.ReadOnlyStorageBuffer, default));
                Assert.Throws<InvalidOperationException>(() =>
                    commands.SetShaderSampler(9, 9, RhiBindingSamplerType.Filtering));

                commands.ResourceBarrier([RhiResourceBarrier.Transition(output, RhiResourceState.Common, RhiResourceState.UnorderedAccess)]);
                commands.SetShaderConstants(0, 0, values);
                commands.SetShaderTexture(0, 1, output, writable: true);
                commands.Dispatch(1, 1, 1);
                commands.ResourceBarrier([RhiResourceBarrier.Transition(output, RhiResourceState.UnorderedAccess, RhiResourceState.Common)]);
                device.Submit(commands);
                device.EndFrame();

                Span<byte> readback = stackalloc byte[sizeof(uint)];
                Assert.True(device.TryReadbackTexture2D(output, readback, out uint width, out uint height));
                Assert.Equal(1u, width);
                Assert.Equal(1u, height);
                Assert.Equal(expectedValue, BitConverter.ToUInt32(readback));
            }
            finally
            {
                device.DestroyTexture(output);
                device.DestroyPipeline(pipeline);
            }
        }
    }

    [Fact]
    public void D3D12GeneratedLayouts_RejectConstantBuffersLargerThan64KiB()
    {
        using var device = new D3D12RhiDevice(new D3D12RhiOptions());
        var layout = new RhiShaderLayout(new RhiShaderBinding(
            0,
            0,
            RhiBindingKind.UniformBuffer,
            RhiBindingVisibility.Compute,
            Register: 0,
            Space: 0,
            ByteSize: 64 * 1024 + 4));

        Assert.Throws<ArgumentException>(() => device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = default,
            ShaderLayout = layout
        }));

        RhiShaderBinding[] bindings = new RhiShaderBinding[33];
        for (uint i = 0; i < bindings.Length; i++)
        {
            bindings[i] = new RhiShaderBinding(
                0,
                i,
                RhiBindingKind.ReadWriteStorageBuffer,
                RhiBindingVisibility.Compute,
                Register: i,
                Space: 0);
        }
        Assert.Throws<ArgumentException>(() => device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = default,
            ShaderLayout = new RhiShaderLayout(bindings)
        }));
    }

    [Fact]
    public void D3D12Rhi_ReportsGpuPassTimestampsAndUploadBytes()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 160;
                o.InitialHeight = 90;
            })
            .AddRenderGraph(o =>
            {
                o.Width = 160;
                o.Height = 90;
                o.ClearColor = new Aibou.Core.Math.Color4(0, 0, 0, 1);
            })
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var buffer = rhi.CreateBuffer(new RhiBufferDesc(64, RhiBufferUsage.Constant, RhiHeapType.Upload));
        host.RunFrames(1);
        var staged = rhi.CreateBuffer(new RhiBufferDesc(1024, RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst));
        Assert.Throws<ArgumentOutOfRangeException>(() => rhi.UploadBufferData<uint>(staged, [1], 1022));
        Assert.Throws<ArgumentOutOfRangeException>(() => rhi.UploadBufferData<byte>(buffer, [1], ulong.MaxValue));
        rhi.DestroyBuffer(staged);
        rhi.UploadBufferData<byte>(buffer, new byte[32]);
        host.RunFrames(1);
        Assert.Equal(32UL, rhi.LastFrameUploadBytes);
        host.RunFrames(rhi.FrameLatency + 1);

        ReadOnlySpan<GpuPassTiming> passes = rhi.GetLastGpuPassTimings();
        Assert.False(passes.IsEmpty);
        Assert.True(passes[0].DurationMs > 0);
        Assert.True(passes[0].StartMs >= 0);
        Assert.Equal(rhi.LastGpuFrameTimeMs, host.Services.GetRequiredService<RendererSubsystem>().RendererMetrics.GpuFrameMilliseconds);
    }

    [Fact]
    public void D3D12Rhi_DeferredDeletionResizeAndShaderReload_WorkCleanly()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 320;
                o.InitialHeight = 180;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 320;
                o.Height = 180;
            })
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        host.RunFrames(3);

        // Verify fence-retired deferred deletion enqueues and retires after GPU frames complete
        var tempBuf = rhi.CreateBuffer(new RhiBufferDesc(1024, RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst));
        rhi.DestroyBuffer(tempBuf);
        Assert.True(rhi.PendingDeferredReleases >= 1);

        host.RunFrames(4);
        Assert.Equal(0, rhi.PendingDeferredReleases);

        // Verify live resize + shader reload work cleanly without crashing
        renderer.Resize(480, 270);
        renderer.ReloadShaders();
        host.RunFrames(4);
        Assert.Equal(0, rhi.PendingDeferredReleases);

        byte[] readback = new byte[480 * 270 * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), readback, out uint rw, out uint rh));
        Assert.Equal(480u, rw);
        Assert.Equal(270u, rh);
    }

    [Fact]
    public void D3D12Rhi_SoftwareAdapterPreference_InitializesAndRenders()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 160;
                o.InitialHeight = 90;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddRenderGraph(o =>
            {
                o.Width = 160;
                o.Height = 90;
            })
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        Assert.True(rhi.Capabilities.IsSoftwareAdapter);

        host.RunFrames(3);
        byte[] pixels = new byte[160 * 90 * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), pixels, out uint w, out uint h));
        Assert.Equal(160u, w);
        Assert.Equal(90u, h);
    }
}
