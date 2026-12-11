using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Runtime;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Benchmarks;

/// <summary>
/// True End-to-End Mixed CPU+GPU Benchmark running simultaneously in the same frame:
/// - 100,000 ECS entities simulated in parallel via persistent JobScheduler
/// - 5x Seed-san.vrm avatars (105 textured MToon primitives) + animated VRM skeletal/morph evaluation
/// - 10,000 GPU-driven props (Compute Frustum-Cull + ExecuteIndirect) composed into the same RenderGraph
/// </summary>
public static class MixedE2EBenchmarkRunner
{
    private struct SimVelocity { public Vector3 Linear; }

    private sealed class ParallelSimSystem(JobScheduler scheduler) : IWorldSystem
    {
        public TickPhase Phase => TickPhase.PrePhysics;
        private JobRangeDelegate? _cachedJob;
        private EntityWorld _world = null!;
        private float _dt;

        public void Execute(EntityWorld world, float deltaTime)
        {
            _world = world;
            _dt = deltaTime;
            var velTable = world.Table<SimVelocity>();
            _cachedJob ??= RunSlice;
            scheduler.DispatchParallelFor(velTable.Count, 8192, _cachedJob);
        }

        private void RunSlice(int start, int end, int _)
        {
            var velTable = _world.Table<SimVelocity>();
            var vels = velTable.Values;
            var ents = velTable.Entities;
            var pos = _world.Transforms.Positions;
            float dt = _dt;
            for (int i = start; i < end; i++)
            {
                pos[ents[i].SlotIndex] += vels[i].Linear * dt;
            }
        }
    }

    public static async Task RunAsync()
    {
        Console.WriteLine("=== Aibou True End-to-End Mixed CPU+GPU Benchmark ===");
        Console.WriteLine("Workload: 100k JobScheduler ECS + 5x Seed-san VRM (105 prims) + 10k GPU-Driven Props + Shadows + PostFX");
        Console.WriteLine($"{"Resolution",-18} | {"CPU avg",8} | {"CPU p99",8} | {"GPU ms",7} | {"FPS",6} | {"Proc Alloc",10} | {"Readback",8}");
        Console.WriteLine(new string('-', 84));

        await RunAtResolutionAsync("1080p (1920x1080)", 1920, 1080);
        await RunAtResolutionAsync("4K    (3840x2160)", 3840, 2160);
    }

    public static void RunWindowed()
    {
        const uint width = 1280;
        const uint height = 720;
        string seedSanPath = @"D:\gamedev\aibou\assets\Seed-san.vrm";

        using var scheduler = new JobScheduler();
        var propPass = new GpuDrivenPropsOverlayPass(10_000, width, height);

        using var host = AibouHostBuilder.Create()
            .UseWindowsPlatform(o =>
            {
                o.Title = "Aibou E2E Stress — 100k ECS + 5x Seed-san VRM + 10k GPU-Driven Props | Drag Orbit, Wheel Zoom, ESC Exit";
                o.Width = width;
                o.Height = height;
                o.Resizable = true;
            })
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
            .AddContentSystem(o => { o.ContentRoot = Path.GetDirectoryName(seedSanPath) ?? AppContext.BaseDirectory; })
            .AddContentProvider(_ => new SyntheticAssetProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o => { o.Width = width; o.Height = height; o.EnableTemporalJitter = false; })
            .AddRenderPass(_ => propPass)
            .AddWorld(maxEntities: 131072)
            .AddWorldRendering()
            .AddRuntime()
            .Build();

        host.Start();
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        world.AddSystem(new ParallelSimSystem(scheduler));

        var velTable = world.Table<SimVelocity>();
        for (int i = 0; i < 100_000; i++)
        {
            var e = world.Spawn();
            velTable.Set(e.Id, new SimVelocity { Linear = new Vector3(0.5f, 0.1f, -0.25f) });
        }

        var vrmHandle = File.Exists(seedSanPath)
            ? content.LoadModelAsync(seedSanPath).GetAwaiter().GetResult()
            : content.LoadModelAsync("e2e://avatar.vrm").GetAwaiter().GetResult();

        for (int i = 0; i < 5; i++)
        {
            var avatar = world.Spawn($"Avatar_{i}");
            avatar.Position = new Vector3((i - 2) * 1.4f, 0f, 0f);
            avatar.Set(RenderModelData.Create(vrmHandle, lodBias: 0.25f));
        }

        var animVrmHandle = content.LoadModelAsync("e2e://avatar.vrm").GetAwaiter().GetResult();
        var animEntity = world.Spawn("AnimatedHero");
        animEntity.Position = new Vector3(0f, 0.7f, 1.8f);
        world.BindModelAnimation(animEntity, animVrmHandle);
        animEntity.Set(RenderModelData.Create(animVrmHandle));

        var cam = world.Spawn("MainCam");
        cam.Set(CameraData.CreatePrimary(new Vector3(0f, 0.9f, 0f)));
        var sun = world.Spawn("Sun");
        sun.Set(DirectionalLightData.CreateDefault());

        var pbrHandle = content.LoadModelAsync("e2e://prop.glb").GetAwaiter().GetResult();
        content.TryGetModel(pbrHandle, out var propModel);
        content.TryGetMesh(propModel!.Meshes[0], out var propMesh);
        propPass.Initialize(rhi, compiler, propMesh!);

        float yaw = 0.0f, pitch = 0.18f, dist = 6.5f;
        bool userInteracted = false;

        Console.WriteLine("Live E2E window running (100k ECS + 5x Seed-san + 10k GPU-driven props)...");
        host.RunWithWindow(dt =>
        {
            var input = platform.Input;
            if (input.WasKeyPressed(KeyCode.Escape)) platform.Window.Dispose();
            if (input.IsMouseButtonDown(MouseButton.Left))
            {
                userInteracted = true;
                yaw -= input.MouseDelta.X * 0.008f;
                pitch = System.Math.Clamp(pitch + input.MouseDelta.Y * 0.006f, -1.2f, 1.2f);
            }
            if (MathF.Abs(input.ScrollWheelDelta) > 0.001f)
            {
                dist = System.Math.Clamp(dist - input.ScrollWheelDelta * 0.35f, 1.5f, 25.0f);
            }
            if (!userInteracted) yaw += (float)dt * 0.35f;

            cam.Position = new Vector3(
                MathF.Sin(yaw) * MathF.Cos(pitch) * dist,
                0.9f + MathF.Sin(pitch) * dist,
                MathF.Cos(yaw) * MathF.Cos(pitch) * dist);
        });

        propPass.Dispose(rhi);
    }

    private static async Task RunAtResolutionAsync(string label, uint width, uint height)
    {
        string seedSanPath = @"D:\gamedev\aibou\assets\Seed-san.vrm";
        using var scheduler = new JobScheduler();
        var profiler = new FrameProfiler(256);
        var propPass = new GpuDrivenPropsOverlayPass(10_000, width, height);

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
            .AddContentSystem(o => { o.ContentRoot = Path.GetDirectoryName(seedSanPath) ?? AppContext.BaseDirectory; })
            .AddContentProvider(_ => new SyntheticAssetProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o => { o.Width = width; o.Height = height; })
            .AddRenderPass(_ => propPass)
            .AddWorld(maxEntities: 131072)
            .AddWorldRendering()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        world.AddSystem(new ParallelSimSystem(scheduler));

        // 1. Spawn 100,000 simulated ECS entities
        var velTable = world.Table<SimVelocity>();
        for (int i = 0; i < 100_000; i++)
        {
            var e = world.Spawn();
            velTable.Set(e.Id, new SimVelocity { Linear = new Vector3(0.5f, 0.1f, -0.25f) });
        }

        // 2. Spawn 5x Seed-san.vrm avatars (or synthetic animated VRM fallback)
        var vrmHandle = File.Exists(seedSanPath)
            ? await content.LoadModelAsync(seedSanPath)
            : await content.LoadModelAsync("e2e://avatar.vrm");

        for (int i = 0; i < 5; i++)
        {
            var avatar = world.Spawn($"Avatar_{i}");
            avatar.Position = new Vector3((i - 2) * 1.4f, 0f, 0f);
            avatar.Set(RenderModelData.Create(vrmHandle, lodBias: 0.25f));
        }

        // Also spawn 1 animated synthetic VRM to actively drive Aibou.Animation skinning + morphs
        var animVrmHandle = await content.LoadModelAsync("e2e://avatar.vrm");
        var animEntity = world.Spawn("AnimatedHero");
        animEntity.Position = new Vector3(0f, 0.2f, 1.5f);
        world.BindModelAnimation(animEntity, animVrmHandle);
        animEntity.Set(RenderModelData.Create(animVrmHandle));

        var cam = world.Spawn("MainCam");
        cam.Position = new Vector3(0f, 1.4f, 5.2f);
        cam.Set(CameraData.CreatePrimary(new Vector3(0f, 0.9f, 0f)));

        var sun = world.Spawn("Sun");
        sun.Set(DirectionalLightData.CreateDefault());

        // 3. Initialize 10,000 GPU-driven props pass in the same RenderGraph
        var pbrHandle = await content.LoadModelAsync("e2e://prop.glb");
        content.TryGetModel(pbrHandle, out var propModel);
        content.TryGetMesh(propModel!.Meshes[0], out var propMesh);
        propPass.Initialize(rhi, compiler, propMesh!);

        // Warmup
        host.RunFrames(20, 1.0 / 60.0);
        profiler.Reset();

        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        host.RunFrames(60, 1.0 / 60.0);
        rhi.WaitIdle();
        long procAlloc = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;

        byte[] readback = new byte[width * height * 4];
        bool ok = rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), readback, out _, out _);

        var s = profiler.ComputeSummary(0);
        double gpuMs = rhi.LastGpuFrameTimeMs;
        double frameMs = System.Math.Max(s.AvgFrameMs, gpuMs);
        double fps = frameMs > 0.0001 ? 1000.0 / frameMs : 0;

        Console.WriteLine($"{label,-18} | {s.AvgFrameMs,5:F2} ms | {s.P99FrameMs,5:F2} ms | {gpuMs,4:F2} ms | {fps,6:F0} | {procAlloc,8} B | {(ok ? "OK" : "FAIL"),8}");
        propPass.Dispose(rhi);
    }

    private sealed class SyntheticAssetProvider : IContentProvider
    {
        public string Name => "E2ESynthetic";
        public bool CanHandle(string uri) => uri.StartsWith("e2e://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            byte[] data = uri.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase)
                ? SampleAssetGenerator.GenerateVrm1HumanoidAvatar()
                : SampleAssetGenerator.GeneratePbrGltf2Glb();
            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }
    }

    private sealed class GpuDrivenPropsOverlayPass(int instanceCount, uint width, uint height) : IRenderPass
    {
        private const string Hlsl = """
        struct PropInst { float4 PosRadius; float4 ColorScale; };
        struct IndirectArgs { uint IndexCount; uint InstanceCount; uint StartIndex; int BaseVertex; uint StartInstance; };

        cbuffer PropCB : register(b1, space0)
        {
            float4x4 ViewProj;
            uint TotalInstances;
            uint IndexCount;
            uint Pad0;
            uint Pad1;
        };

        StructuredBuffer<PropInst>       AllProps     : register(t0, space0);
        RWStructuredBuffer<PropInst>     VisibleProps : register(u0, space0);
        RWStructuredBuffer<IndirectArgs> DrawArgs     : register(u1, space0);

        [numthreads(64,1,1)]
        void ClearCS(uint3 id : SV_DispatchThreadID)
        {
            if (id.x == 0)
            {
                DrawArgs[0].IndexCount = IndexCount;
                DrawArgs[0].InstanceCount = 0;
                DrawArgs[0].StartIndex = 0;
                DrawArgs[0].BaseVertex = 0;
                DrawArgs[0].StartInstance = 0;
            }
        }

        [numthreads(64,1,1)]
        void CullCS(uint3 id : SV_DispatchThreadID)
        {
            if (id.x >= TotalInstances) return;
            PropInst p = AllProps[id.x];
            float4 clip = mul(float4(p.PosRadius.xyz, 1.0), ViewProj);
            float w = clip.w + p.PosRadius.w * 2.0;
            if (clip.w > -p.PosRadius.w && abs(clip.x) <= w && abs(clip.y) <= w && clip.z >= 0.0 && clip.z <= w)
            {
                uint slot;
                InterlockedAdd(DrawArgs[0].InstanceCount, 1, slot);
                VisibleProps[slot] = p;
            }
        }

        struct VSIn { float3 Pos : POSITION; float3 Norm : NORMAL; float2 UV : TEXCOORD0; float4 Tan : TANGENT; uint4 B : BLENDINDICES0; float4 W : BLENDWEIGHT0; };
        struct VSOut { float4 Pos : SV_POSITION; float3 Norm : NORMAL0; float3 Col : COLOR0; };

        VSOut PropVS(VSIn v, uint instId : SV_InstanceID)
        {
            PropInst p = AllProps[instId];
            VSOut o;
            o.Pos = mul(float4(v.Pos * p.ColorScale.w + p.PosRadius.xyz, 1.0), ViewProj);
            o.Norm = v.Norm;
            o.Col = p.ColorScale.rgb;
            return o;
        }

        float4 PropPS(VSOut i) : SV_TARGET0
        {
            float ndl = max(dot(normalize(i.Norm), normalize(float3(0.4, 0.8, 0.5))), 0.2);
            return float4(i.Col * ndl, 1.0);
        }
        """;

        [StructLayout(LayoutKind.Sequential)]
        private struct PropCB { public Matrix4x4 ViewProj; public uint TotalInstances; public uint IndexCount; public uint Pad0; public uint Pad1; }

        private RenderGraphResourceId _hdrColor;
        private RenderGraphResourceId _depth;
        private RhiPipelineHandle _clearPso, _cullPso, _drawPso;
        private RhiBufferHandle _vb, _ib, _allBuf, _visBuf, _argsBuf, _cb;
        private uint _indexCount;
        private readonly RhiResourceBarrier[] _barriers = new RhiResourceBarrier[2];
        private readonly RhiTextureHandle[] _rt = new RhiTextureHandle[1];

        public string Name => "GpuDrivenPropsPass";
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public int Order => 10; // Runs right after MainGeometryPass into the same HdrColor + SceneDepth!

        public void Initialize(IRhiDevice rhi, IShaderCompiler compiler, AibouMesh mesh)
        {
            var lod = mesh.Lods[^1];
            _indexCount = lod.IndexCount;

            _vb = rhi.CreateBuffer(new RhiBufferDesc((ulong)(mesh.Vertices.Length * Unsafe.SizeOf<AibouVertex>()), RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst));
            rhi.UploadBufferData<AibouVertex>(_vb, mesh.Vertices);
            var idxSpan = mesh.Indices.AsSpan((int)lod.IndexOffset, (int)lod.IndexCount);
            _ib = rhi.CreateBuffer(new RhiBufferDesc((ulong)(idxSpan.Length * sizeof(uint)), RhiBufferUsage.Index | RhiBufferUsage.CopyDst));
            rhi.UploadBufferData<uint>(_ib, idxSpan);

            var props = new GpuInstanceData[instanceCount];
            int grid = (int)MathF.Ceiling(MathF.Sqrt(instanceCount));
            for (int i = 0; i < instanceCount; i++)
            {
                int gx = i % grid;
                int gz = i / grid;
                props[i] = new GpuInstanceData
                {
                    PositionAndRadius = new Vector4((gx - grid * 0.5f) * 1.6f, -0.4f, -gz * 1.6f - 4.0f, 0.4f),
                    ColorAndScale = new Vector4(0.35f, 0.55f + (gx % 3) * 0.1f, 0.75f, 0.25f)
                };
            }

            ulong bytes = (ulong)instanceCount * (ulong)Unsafe.SizeOf<GpuInstanceData>();
            _allBuf = rhi.CreateBuffer(new RhiBufferDesc(bytes, RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, (uint)Unsafe.SizeOf<GpuInstanceData>()));
            rhi.UploadBufferData<GpuInstanceData>(_allBuf, props);
            _visBuf = rhi.CreateBuffer(new RhiBufferDesc(bytes, RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource, RhiHeapType.Default, (uint)Unsafe.SizeOf<GpuInstanceData>()));
            _argsBuf = rhi.CreateBuffer(new RhiBufferDesc(64, RhiBufferUsage.UnorderedAccess | RhiBufferUsage.IndirectArgument, RhiHeapType.Default, 20));
            _cb = rhi.CreateBuffer(new RhiBufferDesc(256, RhiBufferUsage.Constant, RhiHeapType.Upload));

            var clearCs = compiler.Compile(new ShaderCompileRequest("E2EClearCS", Hlsl, "ClearCS", ShaderStage.Compute));
            var cullCs = compiler.Compile(new ShaderCompileRequest("E2ECullCS", Hlsl, "CullCS", ShaderStage.Compute));
            var vs = compiler.Compile(new ShaderCompileRequest("E2EPropVS", Hlsl, "PropVS", ShaderStage.Vertex));
            var ps = compiler.Compile(new ShaderCompileRequest("E2EPropPS", Hlsl, "PropPS", ShaderStage.Pixel));

            _clearPso = rhi.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = clearCs.Bytecode });
            _cullPso = rhi.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = cullCs.Bytecode });
            _drawPso = rhi.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = vs.Bytecode,
                PixelShaderBytecode = ps.Bytecode,
                VertexLayout =
                [
                    new("POSITION", 0, RhiVertexFormat.Float3, 0),
                    new("NORMAL", 0, RhiVertexFormat.Float3, 12),
                    new("TEXCOORD", 0, RhiVertexFormat.Float2, 24),
                    new("TANGENT", 0, RhiVertexFormat.Float4, 32),
                    new("BLENDINDICES", 0, RhiVertexFormat.UInt4, 48),
                    new("BLENDWEIGHT", 0, RhiVertexFormat.Float4, 64)
                ],
                ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
                DepthTargetFormat = RhiFormat.D32_Float,
                CullMode = RhiCullMode.Back,
                DepthMode = RhiDepthMode.ReadWriteLessEqual
            });
        }

        public void Setup(RenderGraphBuilder builder)
        {
            _hdrColor = builder.FindTexture("HdrColor");
            _depth = builder.FindTexture("SceneDepth");
            builder.UseTexture(_hdrColor, RhiResourceState.RenderTarget);
            builder.UseTexture(_depth, RhiResourceState.DepthWrite);
        }

        public void Execute(RenderGraphContext ctx)
        {
            var cmd = ctx.CommandList;
            var cb = new PropCB
            {
                ViewProj = Matrix4x4.Transpose(ctx.Scene.Camera.ViewProjectionMatrix),
                TotalInstances = (uint)instanceCount,
                IndexCount = _indexCount
            };
            ctx.Device.UploadBufferData(_cb, MemoryMarshal.CreateReadOnlySpan(ref cb, 1));

            if (ctx.FrameIndex > 1)
            {
                _barriers[0] = RhiResourceBarrier.Transition(_argsBuf, RhiResourceState.IndirectArgument, RhiResourceState.UnorderedAccess);
                _barriers[1] = RhiResourceBarrier.Transition(_visBuf, RhiResourceState.ShaderResource, RhiResourceState.UnorderedAccess);
                cmd.ResourceBarrier(_barriers);
            }

            cmd.SetPipeline(_clearPso);
            cmd.SetConstantBuffer(1, _cb);
            cmd.SetUnorderedAccessBuffer(6, _argsBuf);
            cmd.Dispatch(1, 1, 1);

            cmd.SetPipeline(_cullPso);
            cmd.SetConstantBuffer(1, _cb);
            cmd.SetShaderResourceBuffer(2, _allBuf);
            cmd.SetUnorderedAccessBuffer(5, _visBuf);
            cmd.SetUnorderedAccessBuffer(6, _argsBuf);
            cmd.Dispatch((uint)((instanceCount + 63) / 64), 1, 1);

            _barriers[0] = RhiResourceBarrier.Transition(_argsBuf, RhiResourceState.UnorderedAccess, RhiResourceState.IndirectArgument);
            _barriers[1] = RhiResourceBarrier.Transition(_visBuf, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource);
            cmd.ResourceBarrier(_barriers);

            _rt[0] = ctx.GetTexture(_hdrColor);
            cmd.SetRenderTargets(_rt, ctx.GetTexture(_depth));
            cmd.SetViewport(new RhiViewport(0, 0, width, height));
            cmd.SetScissor(new RhiScissorRect(0, 0, (int)width, (int)height));

            cmd.SetPipeline(_drawPso);
            cmd.SetConstantBuffer(1, _cb);
            cmd.SetShaderResourceBuffer(2, _visBuf);
            cmd.SetVertexBuffer(0, _vb, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(_ib, RhiFormat.R32_UInt);
            cmd.DrawIndexedIndirect(_argsBuf, 1);
        }

        public void Dispose(IRhiDevice rhi)
        {
            rhi.DestroyBuffer(_vb);
            rhi.DestroyBuffer(_ib);
            rhi.DestroyBuffer(_allBuf);
            rhi.DestroyBuffer(_visBuf);
            rhi.DestroyBuffer(_argsBuf);
            rhi.DestroyBuffer(_cb);
            rhi.DestroyPipeline(_clearPso);
            rhi.DestroyPipeline(_cullPso);
            rhi.DestroyPipeline(_drawPso);
        }
    }
}
