using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Math;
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
/// EVE Online-scale Fleet Battle benchmark comparing CPU-submitted <see cref="RenderScene"/> instances
/// against GPU-driven Compute Frustum-Cull + <c>ExecuteIndirect</c> across 1,000 to 50,000 live orbital ships.
/// </summary>
public static class EveFleetBenchmarkRunner
{
    private struct OrbitShip
    {
        public float Angle;
        public float AngularSpeed;
        public float Radius;
        public float Altitude;
    }

    private sealed class FleetOrbitSystem(JobScheduler scheduler) : IWorldSystem
    {
        public TickPhase Phase => TickPhase.PrePhysics;
        private JobRangeDelegate? _cachedJob;
        private EntityWorld _world = null!;
        private float _dt;

        public void Execute(EntityWorld world, float deltaTime)
        {
            _world = world;
            _dt = deltaTime;
            var table = world.Table<OrbitShip>();
            _cachedJob ??= RunSlice;
            scheduler.DispatchParallelFor(table.Count, 2048, _cachedJob);
        }

        private void RunSlice(int start, int end, int _)
        {
            var table = _world.Table<OrbitShip>();
            var ships = table.Values;
            var ents = table.Entities;
            var pos = _world.Transforms.Positions;
            float dt = _dt;
            for (int i = start; i < end; i++)
            {
                ref var ship = ref ships[i];
                ship.Angle += ship.AngularSpeed * dt;
                float s = MathF.Sin(ship.Angle);
                float c = MathF.Cos(ship.Angle);
                pos[ents[i].SlotIndex] = new Vector3(c * ship.Radius, ship.Altitude, s * ship.Radius);
            }
        }
    }

    public static async Task RunAsync(string? tracePath = null)
    {
        Console.WriteLine("=== Aibou EVE-Fleet Scale Benchmark (1080p, Direct3D 12) ===");
        Console.WriteLine("Compares CPU-submitted RenderScene draws vs. GPU-driven Compute Cull + ExecuteIndirect.");
        Console.WriteLine($"{"Mode & Fleet Size",-30} | {"Ships",6} | {"CPU work",8} | {"GPU avg",8} | {"GPU p99",8} | {"FPS",5} | {"MaxDrop",7} | {"Alloc/60f",10}");
        Console.WriteLine(new string('-', 104));

        // Part A: CPU-submitted RenderScene path (shows exact CPU draw-submission ceiling)
        await RunCpuSubmittedFleetAsync("CPU RenderScene |  1,000 ships", 1_000);
        await RunCpuSubmittedFleetAsync("CPU RenderScene |  4,000 ships", 4_000);
        await RunCpuSubmittedFleetAsync("CPU RenderScene | 10,000 ships", 10_000);

        Console.WriteLine(new string('-', 104));

        // Part B: GPU-driven ExecuteIndirect path (same parallel ECS orbital sim + compute frustum cull)
        await RunGpuDrivenFleetAsync("GPU Indirect    |  1,000 ships", 1_000);
        await RunGpuDrivenFleetAsync("GPU Indirect    | 10,000 ships", 10_000);
        await RunGpuDrivenFleetAsync("GPU Indirect    | 50,000 ships", 50_000, tracePath);
    }

    public static void RunWindowed(int shipCount = 50_000)
    {
        const uint width = 1280;
        const uint height = 720;
        using var scheduler = new JobScheduler();
        var fleetPass = new GpuDrivenFleetPass(shipCount, width, height);

        using var host = AibouHostBuilder.Create()
            .UseWindowsPlatform(o =>
            {
                o.Title = $"Aibou EVE-Fleet — {shipCount:N0} GPU-Driven ExecuteIndirect Orbital Ships | Drag Orbit, Wheel Zoom, ESC Exit";
                o.Width = width;
                o.Height = height;
                o.Resizable = false;
            })
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
            .AddContentSystem()
            .AddContentProvider(_ => new FleetAssetProvider())
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.EnableTemporalJitter = false;
                o.UseGlobalIllumination(false)
                 .UsePostProcessing(bloom: true, fxaa: true);
            })
            .AddRenderPass(_ => fleetPass)
            .AddWorld(maxEntities: System.Math.Max(65536, shipCount + 64))
            .AddWorldRendering()
            .AddRuntime()
            .Build();

        host.Start();
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var world = host.Services.GetRequiredService<EntityWorld>();
        world.AddSystem(new FleetOrbitSystem(scheduler));

        renderer.Scene.BloomThreshold = 0.75f;
        renderer.Scene.BloomIntensity = 0.35f;

        var orbitTable = world.Table<OrbitShip>();
        var rng = new Random(1337);
        for (int i = 0; i < shipCount; i++)
        {
            float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
            float radius = 15.0f + (float)(rng.NextDouble() * 110.0);
            float alt = (float)((rng.NextDouble() - 0.5) * 40.0);
            var ship = world.Spawn();
            ship.Position = new Vector3(MathF.Cos(angle) * radius, alt, MathF.Sin(angle) * radius);
            orbitTable.Set(ship.Id, new OrbitShip
            {
                Angle = angle,
                AngularSpeed = 0.08f + (float)(rng.NextDouble() * 0.16),
                Radius = radius,
                Altitude = alt
            });
        }

        var shipModelHandle = content.LoadModelAsync("fleet://ship.glb").GetAwaiter().GetResult();
        content.TryGetModel(shipModelHandle, out var shipModel);
        content.TryGetMesh(shipModel!.Meshes[0], out var shipMesh);
        fleetPass.Initialize(rhi, compiler, shipMesh!, world);

        var cam = world.Spawn("FleetCam");
        cam.Set(CameraData.CreatePrimary(Vector3.Zero));
        var sun = world.Spawn("Sun");
        sun.Set(DirectionalLightData.CreateDefault());

        float yaw = 0.0f, pitch = 0.32f, dist = 145.0f;
        bool userInteracted = false;

        Console.WriteLine($"Live EVE-Fleet window running ({shipCount:N0} GPU-driven orbital ships)...");
        host.RunWithWindow(dt =>
        {
            var input = platform.Input;
            if (input.WasKeyPressed(KeyCode.Escape)) platform.Window.Dispose();
            if (input.IsMouseButtonDown(MouseButton.Left))
            {
                userInteracted = true;
                yaw -= input.MouseDelta.X * 0.008f;
                pitch = System.Math.Clamp(pitch + input.MouseDelta.Y * 0.006f, -1.35f, 1.35f);
            }
            if (MathF.Abs(input.ScrollWheelDelta) > 0.001f)
            {
                dist = System.Math.Clamp(dist - input.ScrollWheelDelta * 8.0f, 12.0f, 320.0f);
            }
            if (!userInteracted) yaw += (float)dt * 0.12f;

            cam.Position = new Vector3(
                MathF.Sin(yaw) * MathF.Cos(pitch) * dist,
                MathF.Sin(pitch) * dist,
                MathF.Cos(yaw) * MathF.Cos(pitch) * dist);
        });

        fleetPass.Dispose(rhi);
    }

    private static async Task RunCpuSubmittedFleetAsync(string label, int shipCount)
    {
        const uint width = 1920;
        const uint height = 1080;
        int maxDraws = System.Math.Max(16_384, shipCount * 6);
        using var scheduler = new JobScheduler();
        var profiler = new FrameProfiler();

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
            .AddContentSystem()
            .AddContentProvider(_ => new FleetAssetProvider())
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.MaxSceneInstances = System.Math.Max(8192, shipCount + 64);
                o.MaxDrawsPerFrame = maxDraws;
                o.UseGlobalIllumination(false);
            })
            .AddWorld(maxEntities: System.Math.Max(8192, shipCount + 64))
            .AddWorldRendering()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();
        world.AddSystem(new FleetOrbitSystem(scheduler));

        var shipModel = await content.LoadModelAsync("fleet://ship.glb");
        var orbitTable = world.Table<OrbitShip>();
        var rng = new Random(1337);
        for (int i = 0; i < shipCount; i++)
        {
            float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
            float radius = 15.0f + (float)(rng.NextDouble() * 110.0);
            float alt = (float)((rng.NextDouble() - 0.5) * 40.0);
            var ship = world.Spawn();
            ship.Position = new Vector3(MathF.Cos(angle) * radius, alt, MathF.Sin(angle) * radius);
            ship.Scale = new Vector3(0.6f);
            orbitTable.Set(ship.Id, new OrbitShip
            {
                Angle = angle,
                AngularSpeed = 0.05f + (float)(rng.NextDouble() * 0.12),
                Radius = radius,
                Altitude = alt
            });
            ship.Set(RenderModelData.Create(shipModel));
        }

        var cam = world.Spawn("FleetCam");
        cam.Position = new Vector3(0f, 55f, 150f);
        cam.Set(CameraData.CreatePrimary(Vector3.Zero));
        var sun = world.Spawn("Sun");
        sun.Set(DirectionalLightData.CreateDefault());

        host.RunFrames(BenchmarkPassReport.WarmupFrames, 1.0 / 60.0);
        rhi.WaitIdle();
        profiler.Reset();

        BenchmarkPassReport.RunMeasuredFrames(host, renderer, rhi, null, out var metrics);

        var s = profiler.ComputeSummary(0);
        double cpuWorkMs = System.Math.Max(0.0, s.AvgFrameMs - metrics.AvgFenceWaitMs);
        double frameMs = System.Math.Max(s.AvgFrameMs, metrics.AvgGpuMs);
        double fps = frameMs > 0.0001 ? 1000.0 / frameMs : 0;

        Console.WriteLine(
            $"{label,-30} | {shipCount,6} | {cpuWorkMs,5:F2} ms | {metrics.AvgGpuMs,5:F2} ms | {metrics.P99GpuMs,5:F2} ms | {fps,5:F0} | {metrics.MaxDrawsDropped,7} | {metrics.AllocatedBytes,8} B");
        if (shipCount == 10_000) BenchmarkPassReport.Print(renderer, metrics.LastFrameUploadBytes);
    }

    private static async Task RunGpuDrivenFleetAsync(string label, int shipCount, string? tracePath = null)
    {
        const uint width = 1920;
        const uint height = 1080;
        using var scheduler = new JobScheduler();
        var profiler = new FrameProfiler();
        var fleetPass = new GpuDrivenFleetPass(shipCount, width, height);

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
            .AddContentSystem()
            .AddContentProvider(_ => new FleetAssetProvider())
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.UseGlobalIllumination(false);
            })
            .AddRenderPass(_ => fleetPass)
            .AddWorld(maxEntities: System.Math.Max(65536, shipCount + 64))
            .AddWorldRendering()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();
        world.AddSystem(new FleetOrbitSystem(scheduler));

        var orbitTable = world.Table<OrbitShip>();
        var rng = new Random(1337);
        for (int i = 0; i < shipCount; i++)
        {
            float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
            float radius = 15.0f + (float)(rng.NextDouble() * 110.0);
            float alt = (float)((rng.NextDouble() - 0.5) * 40.0);
            var ship = world.Spawn();
            ship.Position = new Vector3(MathF.Cos(angle) * radius, alt, MathF.Sin(angle) * radius);
            orbitTable.Set(ship.Id, new OrbitShip
            {
                Angle = angle,
                AngularSpeed = 0.05f + (float)(rng.NextDouble() * 0.12),
                Radius = radius,
                Altitude = alt
            });
        }

        var shipModelHandle = await content.LoadModelAsync("fleet://ship.glb");
        content.TryGetModel(shipModelHandle, out var shipModel);
        content.TryGetMesh(shipModel!.Meshes[0], out var shipMesh);
        fleetPass.Initialize(rhi, compiler, shipMesh!, world);

        var cam = world.Spawn("FleetCam");
        cam.Position = new Vector3(0f, 55f, 150f);
        cam.Set(CameraData.CreatePrimary(Vector3.Zero));
        var sun = world.Spawn("Sun");
        sun.Set(DirectionalLightData.CreateDefault());

        host.RunFrames(BenchmarkPassReport.WarmupFrames, 1.0 / 60.0);
        rhi.WaitIdle();
        profiler.Reset();

        PerfettoTraceRecorder? trace = BenchmarkPassReport.RunMeasuredFrames(host, renderer, rhi, tracePath, out var metrics);

        var s = profiler.ComputeSummary(0);
        double cpuWorkMs = System.Math.Max(0.0, s.AvgFrameMs - metrics.AvgFenceWaitMs);
        double frameMs = System.Math.Max(s.AvgFrameMs, metrics.AvgGpuMs);
        double fps = frameMs > 0.0001 ? 1000.0 / frameMs : 0;

        Console.WriteLine(
            $"{label,-30} | {shipCount,6} | {cpuWorkMs,5:F2} ms | {metrics.AvgGpuMs,5:F2} ms | {metrics.P99GpuMs,5:F2} ms | {fps,5:F0} | {metrics.MaxDrawsDropped,7} | {metrics.AllocatedBytes,8} B");
        if (shipCount == 50_000) BenchmarkPassReport.Print(renderer, metrics.LastFrameUploadBytes);
        if (trace is not null) BenchmarkPassReport.CompleteTrace(host, rhi, trace, tracePath!);

        fleetPass.Dispose(rhi);
    }

    private sealed class FleetAssetProvider : IContentProvider
    {
        public string Name => "EveFleetSynthetic";
        public bool CanHandle(string uri) => uri.StartsWith("fleet://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            byte[] data = SampleAssetGenerator.GeneratePbrGltf2Glb();
            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }
    }

    private sealed class GpuDrivenFleetPass(int shipCount, uint width, uint height) : IRenderPass
    {
        private const string Hlsl = """
        struct ShipInst { float4 PosRadius; float4 ColorScale; };
        struct IndirectArgs { uint IndexCount; uint InstanceCount; uint StartIndex; int BaseVertex; uint StartInstance; };

        cbuffer FleetCB : register(b1, space0)
        {
            float4x4 ViewProj;
            uint TotalInstances;
            uint IndexCount;
            uint Pad0;
            uint Pad1;
        };

        StructuredBuffer<ShipInst>       AllShips     : register(t0, space0);
        RWStructuredBuffer<ShipInst>     VisibleShips : register(u0, space0);
        RWStructuredBuffer<IndirectArgs> Args         : register(u1, space0);

        [numthreads(64, 1, 1)]
        void ClearCS(uint3 dtid : SV_DispatchThreadID)
        {
            if (dtid.x == 0)
            {
                Args[0].IndexCount = IndexCount;
                Args[0].InstanceCount = 0;
                Args[0].StartIndex = 0;
                Args[0].BaseVertex = 0;
                Args[0].StartInstance = 0;
            }
        }

        [numthreads(64, 1, 1)]
        void CullCS(uint3 dtid : SV_DispatchThreadID)
        {
            uint idx = dtid.x;
            if (idx >= TotalInstances) return;
            ShipInst inst = AllShips[idx];
            float4 clip = mul(float4(inst.PosRadius.xyz, 1.0), ViewProj);
            float bound = clip.w + inst.PosRadius.w * 2.0;
            if (clip.w > 0.01 && abs(clip.x) <= bound && abs(clip.y) <= bound && clip.z >= -inst.PosRadius.w && clip.z <= bound)
            {
                uint slot;
                InterlockedAdd(Args[0].InstanceCount, 1, slot);
                VisibleShips[slot] = inst;
            }
        }

        struct VSIn
        {
            float3 Pos : POSITION;
            float3 Nrm : NORMAL;
            uint InstId : SV_InstanceID;
        };
        struct VSOut { float4 Pos : SV_Position; float3 Nrm : NORMAL; float3 Col : COLOR; };

        VSOut ShipVS(VSIn v)
        {
            ShipInst inst = AllShips[v.InstId];
            float3 wp = v.Pos * inst.ColorScale.w + inst.PosRadius.xyz;
            VSOut o;
            o.Pos = mul(float4(wp, 1.0), ViewProj);
            o.Nrm = v.Nrm;
            o.Col = inst.ColorScale.xyz;
            return o;
        }

        float4 ShipPS(VSOut i) : SV_Target0
        {
            float ndl = saturate(dot(normalize(i.Nrm), normalize(float3(0.4, 0.8, 0.3)))) * 0.8 + 0.2;
            return float4(i.Col * ndl, 1.0);
        }
        """;

        [StructLayout(LayoutKind.Sequential)]
        private struct FleetCb { public Matrix4x4 ViewProj; public uint Total; public uint IndexCount; public uint P0; public uint P1; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ShipInst { public Vector4 PosRadius; public Vector4 ColorScale; }

        private RenderGraphResourceId _hdr;
        private RenderGraphResourceId _depth;
        private RhiBufferHandle _vb, _ib, _vis, _args;
        private readonly RhiBufferHandle[] _all = new RhiBufferHandle[3];
        private readonly RhiBufferHandle[] _cb = new RhiBufferHandle[3];
        private RhiPipelineHandle _clearPso, _cullPso, _drawPso;
        private uint _indexCount;
        private EntityWorld? _world;
        private ShipInst[] _staging = [];
        private readonly RhiResourceBarrier[] _barriers = new RhiResourceBarrier[2];
        private readonly RhiTextureHandle[] _rt = new RhiTextureHandle[1];

        public string Name => "GpuDrivenFleetPass";
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public int Order => 10;

        public void Initialize(IRhiDevice rhi, IShaderCompiler compiler, AibouMesh mesh, EntityWorld world)
        {
            _world = world;
            var lod = mesh.Lods[^1];
            _indexCount = lod.IndexCount;

            _vb = rhi.CreateBuffer(new RhiBufferDesc((ulong)(mesh.Vertices.Length * Unsafe.SizeOf<AibouVertex>()), RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst));
            rhi.UploadBufferData<AibouVertex>(_vb, mesh.Vertices);
            var idxSpan = mesh.Indices.AsSpan((int)lod.IndexOffset, (int)lod.IndexCount);
            _ib = rhi.CreateBuffer(new RhiBufferDesc((ulong)(idxSpan.Length * sizeof(uint)), RhiBufferUsage.Index | RhiBufferUsage.CopyDst));
            rhi.UploadBufferData<uint>(_ib, idxSpan);

            _staging = new ShipInst[shipCount];
            var rng = new Random(99);
            for (int i = 0; i < shipCount; i++)
            {
                _staging[i] = new ShipInst
                {
                    PosRadius = new Vector4(0f, 0f, 0f, 1.0f),
                    ColorScale = new Vector4(
                        0.4f + (float)rng.NextDouble() * 0.6f,
                        0.5f + (float)rng.NextDouble() * 0.5f,
                        0.7f + (float)rng.NextDouble() * 0.3f,
                        0.6f)
                };
            }

            ulong sz = (ulong)(shipCount * Unsafe.SizeOf<ShipInst>());
            for (int i = 0; i < 3; i++)
            {
                _all[i] = rhi.CreateBuffer(new RhiBufferDesc(sz, RhiBufferUsage.ShaderResource, RhiHeapType.Upload, (uint)Unsafe.SizeOf<ShipInst>(), DebugName: $"FleetAll_{i}"));
                _cb[i] = rhi.CreateBuffer(new RhiBufferDesc(256, RhiBufferUsage.Constant, RhiHeapType.Upload, DebugName: $"FleetCb_{i}"));
            }
            _vis = rhi.CreateBuffer(new RhiBufferDesc(sz, RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource, RhiHeapType.Default, (uint)Unsafe.SizeOf<ShipInst>()));
            _args = rhi.CreateBuffer(new RhiBufferDesc(64, RhiBufferUsage.UnorderedAccess | RhiBufferUsage.IndirectArgument, RhiHeapType.Default, 20));

            var clearCs = compiler.Compile(new ShaderCompileRequest("FleetClear", Hlsl, "ClearCS", ShaderStage.Compute));
            var cullCs = compiler.Compile(new ShaderCompileRequest("FleetCull", Hlsl, "CullCS", ShaderStage.Compute));
            var vs = compiler.Compile(new ShaderCompileRequest("FleetVS", Hlsl, "ShipVS", ShaderStage.Vertex));
            var ps = compiler.Compile(new ShaderCompileRequest("FleetPS", Hlsl, "ShipPS", ShaderStage.Pixel));
            _clearPso = rhi.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = clearCs.Bytecode });
            _cullPso = rhi.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = cullCs.Bytecode });
            _drawPso = rhi.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = vs.Bytecode,
                PixelShaderBytecode = ps.Bytecode,
                VertexLayout =
                [
                    new("POSITION", 0, RhiVertexFormat.Float3, 0),
                    new("NORMAL", 0, RhiVertexFormat.Float3, 12)
                ],
                ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
                DepthTargetFormat = RhiFormat.D24_UNorm_S8_UInt,
                CullMode = RhiCullMode.None,
                DepthMode = RhiDepthMode.ReadWriteLessEqual
            });
        }

        public void Setup(RenderGraphBuilder builder)
        {
            _hdr = builder.FindTexture("HdrColor");
            _depth = builder.FindTexture("SceneDepth");
            builder.UseTexture(_hdr, RhiResourceState.RenderTarget);
            builder.UseTexture(_depth, RhiResourceState.DepthWrite);
        }

        public void Execute(RenderGraphContext ctx)
        {
            int slot = (int)(ctx.FrameIndex % 3UL);
            RhiBufferHandle allBuf = _all[slot];
            RhiBufferHandle cbBuf = _cb[slot];

            // Sync live ECS orbital positions into per-frame-slot upload buffer (0 B alloc)
            if (_world is not null)
            {
                var table = _world.Table<OrbitShip>();
                var ents = table.Entities;
                var pos = _world.Transforms.Positions;
                int count = System.Math.Min(table.Count, _staging.Length);
                for (int i = 0; i < count; i++)
                {
                    Vector3 p = pos[ents[i].SlotIndex];
                    _staging[i].PosRadius = new Vector4(p.X, p.Y, p.Z, 1.0f);
                }
                ctx.Device.UploadBufferData<ShipInst>(allBuf, _staging);
            }

            var cb = new FleetCb
            {
                ViewProj = Matrix4x4.Transpose(ctx.Scene.Camera.ViewProjectionMatrix),
                Total = (uint)shipCount,
                IndexCount = _indexCount
            };
            ctx.Device.UploadBufferData(cbBuf, MemoryMarshal.CreateReadOnlySpan(ref cb, 1));

            var cmd = ctx.CommandList;
            if (ctx.FrameIndex > 1)
            {
                _barriers[0] = RhiResourceBarrier.Transition(_args, RhiResourceState.IndirectArgument, RhiResourceState.UnorderedAccess);
                _barriers[1] = RhiResourceBarrier.Transition(_vis, RhiResourceState.ShaderResource, RhiResourceState.UnorderedAccess);
                cmd.ResourceBarrier(_barriers);
            }

            cmd.SetPipeline(_clearPso);
            cmd.SetConstantBuffer(1, cbBuf);
            cmd.SetUnorderedAccessBuffer(6, _args);
            cmd.Dispatch(1, 1, 1);

            cmd.SetPipeline(_cullPso);
            cmd.SetConstantBuffer(1, cbBuf);
            cmd.SetShaderResourceBuffer(2, allBuf);
            cmd.SetUnorderedAccessBuffer(5, _vis);
            cmd.SetUnorderedAccessBuffer(6, _args);
            cmd.Dispatch((uint)((shipCount + 63) / 64), 1, 1);

            _barriers[0] = RhiResourceBarrier.Transition(_args, RhiResourceState.UnorderedAccess, RhiResourceState.IndirectArgument);
            _barriers[1] = RhiResourceBarrier.Transition(_vis, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource);
            cmd.ResourceBarrier(_barriers);

            _rt[0] = ctx.GetTexture(_hdr);
            cmd.SetViewport(new RhiViewport(0, 0, width, height));
            cmd.SetScissor(new RhiScissorRect(0, 0, (int)width, (int)height));
            cmd.SetRenderTargets(_rt, ctx.GetTexture(_depth));
            cmd.SetPipeline(_drawPso);
            cmd.SetConstantBuffer(1, cbBuf);
            cmd.SetShaderResourceBuffer(2, _vis);
            cmd.SetVertexBuffer(0, _vb, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(_ib, RhiFormat.R32_UInt);
            cmd.DrawIndexedIndirect(_args, 1);
        }

        public void Dispose(IRhiDevice rhi)
        {
            rhi.DestroyPipeline(_clearPso);
            rhi.DestroyPipeline(_cullPso);
            rhi.DestroyPipeline(_drawPso);
            rhi.DestroyBuffer(_vb);
            rhi.DestroyBuffer(_ib);
            for (int i = 0; i < 3; i++)
            {
                if (_all[i].IsValid) rhi.DestroyBuffer(_all[i]);
                if (_cb[i].IsValid) rhi.DestroyBuffer(_cb[i]);
            }
            rhi.DestroyBuffer(_vis);
            rhi.DestroyBuffer(_args);
        }
    }
}
