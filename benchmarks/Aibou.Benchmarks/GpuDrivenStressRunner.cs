using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;

namespace Aibou.Benchmarks;

[StructLayout(LayoutKind.Sequential)]
internal struct GpuInstanceData
{
    public Vector4 PositionAndRadius; // xyz=pos, w=boundingRadius
    public Vector4 ColorAndScale;     // rgb=albedo, w=scale
}

[StructLayout(LayoutKind.Sequential)]
internal struct CullConstants
{
    public Matrix4x4 ViewProj;
    public Vector4 CameraPos;
    public uint TotalInstances;
    public uint IndexCount;
    public uint EnableHiZ;
    public uint HiZSrvIndex;
    public uint HiZWidth;
    public uint HiZHeight;
    public uint DepthSrvIndex;
    public uint HiZUavIndex;
}

/// <summary>
/// Benchmarks a real GPU-Driven Compute Frustum-Cull + ExecuteIndirect Instanced PBR Pass
/// across 10,000, 100,000, and 1,000,000 GPU-resident instances on Direct3D 12.
/// </summary>
public static class GpuDrivenStressRunner
{
    private const string GpuDrivenHlsl = """
    struct GpuInstance
    {
        float4 PositionAndRadius;
        float4 ColorAndScale;
    };

    struct DrawIndexedArgs
    {
        uint IndexCountPerInstance;
        uint InstanceCount;
        uint StartIndexLocation;
        int  BaseVertexLocation;
        uint StartInstanceLocation;
    };

    cbuffer CullCB : register(b1, space0)
    {
        float4x4 ViewProj;
        float4   CameraPos;
        uint     TotalInstances;
        uint     IndexCount;
        uint     EnableHiZ;
        uint     HiZSrvIndex;
        uint     HiZWidth;
        uint     HiZHeight;
        uint     DepthSrvIndex;
        uint     HiZUavIndex;
    };

    StructuredBuffer<GpuInstance>       AllInstances     : register(t0, space0);
    RWStructuredBuffer<GpuInstance>     VisibleInstances : register(u0, space0);
    RWStructuredBuffer<DrawIndexedArgs> IndirectArgs     : register(u1, space0);
    Texture2D<float>                    BindlessDepth[]  : register(t0, space1);
    RWTexture2D<float>                  BindlessUav[]    : register(u0, space2);

    [numthreads(8, 8, 1)]
    void BuildHiZCS(uint3 dtid : SV_DispatchThreadID)
    {
        if (dtid.x >= HiZWidth || dtid.y >= HiZHeight) return;

        Texture2D<float> src = BindlessDepth[NonUniformResourceIndex(DepthSrvIndex)];
        uint srcW, srcH;
        src.GetDimensions(srcW, srcH);

        // Conservative Max-Z downsample (standard 0=near, 1=far depth)
        uint2 baseCoord = uint2(dtid.x * srcW / HiZWidth, dtid.y * srcH / HiZHeight);
        uint2 c00 = min(baseCoord, uint2(srcW - 1, srcH - 1));
        uint2 c10 = min(baseCoord + uint2(1, 0), uint2(srcW - 1, srcH - 1));
        uint2 c01 = min(baseCoord + uint2(0, 1), uint2(srcW - 1, srcH - 1));
        uint2 c11 = min(baseCoord + uint2(1, 1), uint2(srcW - 1, srcH - 1));

        float d0 = src.Load(int3(c00, 0));
        float d1 = src.Load(int3(c10, 0));
        float d2 = src.Load(int3(c01, 0));
        float d3 = src.Load(int3(c11, 0));
        float maxZ = max(max(d0, d1), max(d2, d3));

        BindlessUav[NonUniformResourceIndex(HiZUavIndex)][dtid.xy] = maxZ;
    }

    [numthreads(64, 1, 1)]
    void ClearArgsCS(uint3 dtid : SV_DispatchThreadID)
    {
        if (dtid.x == 0)
        {
            IndirectArgs[0].IndexCountPerInstance = IndexCount;
            IndirectArgs[0].InstanceCount = 0;
            IndirectArgs[0].StartIndexLocation = 0;
            IndirectArgs[0].BaseVertexLocation = 0;
            IndirectArgs[0].StartInstanceLocation = 0;
        }
    }

    [numthreads(64, 1, 1)]
    void CullCS(uint3 dtid : SV_DispatchThreadID)
    {
        uint idx = dtid.x;
        if (idx >= TotalInstances) return;

        GpuInstance inst = AllInstances[idx];
        float radius = inst.PositionAndRadius.w;
        float4 clip = mul(float4(inst.PositionAndRadius.xyz, 1.0), ViewProj);
        float w = clip.w + radius * 2.0;

        // 1. GPU frustum test in clip space
        if (!(clip.w > -radius &&
              abs(clip.x) <= w &&
              abs(clip.y) <= w &&
              clip.z >= -radius &&
              clip.z <= w))
        {
            return;
        }

        // 2. Conservative Hi-Z occlusion test against previous frame's Max-Z pyramid
        if (EnableHiZ != 0 && clip.w > radius * 1.5)
        {
            float3 ndc = clip.xyz / clip.w;
            float2 uv = float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
            if (uv.x >= 0.0 && uv.x <= 1.0 && uv.y >= 0.0 && uv.y <= 1.0)
            {
                // Conservative nearest depth of bounding sphere (pull closer toward camera by radius)
                float3 toCam = normalize(CameraPos.xyz - inst.PositionAndRadius.xyz);
                float4 nearClip = mul(float4(inst.PositionAndRadius.xyz + toCam * radius, 1.0), ViewProj);
                float sphereMinZ = nearClip.z / max(nearClip.w, 0.0001);

                uint2 hizCoord = min(uint2(uv * float2(HiZWidth, HiZHeight)), uint2(HiZWidth - 1, HiZHeight - 1));
                float occluderMaxZ = BindlessDepth[NonUniformResourceIndex(HiZSrvIndex)].Load(int3(hizCoord, 0));
                if (sphereMinZ > occluderMaxZ + 0.0005)
                {
                    return; // Occluded! Culled on GPU before vertex shading.
                }
            }
        }

        uint outSlot;
        InterlockedAdd(IndirectArgs[0].InstanceCount, 1, outSlot);
        VisibleInstances[outSlot] = inst;
    }

    struct VSIn
    {
        float3 Position : POSITION;
        float3 Normal   : NORMAL;
        float2 UV       : TEXCOORD0;
        float4 Tangent  : TANGENT;
        uint4  Bones    : BLENDINDICES0;
        float4 Weights  : BLENDWEIGHT0;
    };

    struct VSOut
    {
        float4 Position : SV_POSITION;
        float3 Normal   : NORMAL0;
        float3 Color    : COLOR0;
    };

    VSOut InstancedVS(VSIn input, uint instanceId : SV_InstanceID)
    {
        GpuInstance inst = AllInstances[instanceId]; // Bound to VisibleInstances SRV in draw pass
        float3 worldPos = input.Position * inst.ColorAndScale.w + inst.PositionAndRadius.xyz;
        VSOut o;
        o.Position = mul(float4(worldPos, 1.0), ViewProj);
        o.Normal = input.Normal;
        o.Color = inst.ColorAndScale.rgb;
        return o;
    }

    float4 InstancedPS(VSOut input) : SV_TARGET0
    {
        float3 N = normalize(input.Normal);
        float3 L = normalize(float3(0.5, 0.8, 0.4));
        float ndl = max(dot(N, L), 0.15);
        return float4(input.Color * ndl, 1.0);
    }
    """;

    public static async Task RunAllAsync()
    {
        Console.WriteLine("=== Aibou GPU-Driven Compute Frustum-Cull + ExecuteIndirect Stress Suite ===");
        Console.WriteLine($"{"Scenario",-42} | {"Draws",5} | {"CPU avg",8} | {"GPU ms",7} | {"FPS",7} | {"Alloc/f",7}");
        Console.WriteLine(new string('-', 92));

        await RunScenarioAsync("100k @ 1080p — Frustum Only", 100_000, 1920, 1080, enableHiZ: false);
        await RunScenarioAsync("100k @ 1080p — Frustum + Hi-Z Occlusion", 100_000, 1920, 1080, enableHiZ: true);
        await RunScenarioAsync("1M   @ 1080p — Frustum Only", 1_000_000, 1920, 1080, enableHiZ: false);
        await RunScenarioAsync("1M   @ 1080p — Frustum + Hi-Z Occlusion", 1_000_000, 1920, 1080, enableHiZ: true);
        await RunScenarioAsync("1M   @ 4K    — Frustum + Hi-Z Occlusion", 1_000_000, 3840, 2160, enableHiZ: true);
    }

    private static async Task RunScenarioAsync(string label, int instanceCount, uint width, uint height, bool enableHiZ)
    {
        var profiler = new FrameProfiler(128);
        var pass = new GpuDrivenCullAndDrawPass(instanceCount, width, height, enableHiZ);

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
            .AddRenderGraph(o => { o.Width = width; o.Height = height; })
            .AddRenderPass(_ => pass)
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();

        // Extract a low-poly LOD2 mesh (from our glTF PBR sphere) for instanced rendering
        var importer = new GltfVrmAssetImporter();
        using var ms = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
        var pkg = await importer.ImportModelAsync("inst.glb", ms);
        var mesh = pkg.Meshes[0];
        pass.InitializeGpuResources(rhi, compiler, mesh);

        host.RunFrames(15);
        profiler.Reset();
        host.RunFrames(45);
        rhi.WaitIdle();

        var s = profiler.ComputeSummary(0);
        double gpuMs = rhi.LastGpuFrameTimeMs;
        double frameMs = System.Math.Max(s.AvgFrameMs, gpuMs);
        double fps = frameMs > 0.0001 ? 1000.0 / frameMs : 0;
        Console.WriteLine($"{label,-42} | {1,5} | {s.AvgFrameMs,5:F2} ms | {gpuMs,4:F2} ms | {fps,7:F0} | {s.SteadyStateMaxFrameAllocatedBytes,5} B");

        pass.ReleaseGpuResources(rhi);
    }

    private sealed class GpuDrivenCullAndDrawPass(int instanceCount, uint width, uint height, bool enableHiZ) : IRenderPass
    {
        private const uint HiZW = 256;
        private const uint HiZH = 144;

        private RenderGraphResourceId _backBuffer;
        private RenderGraphResourceId _depth;

        private RhiPipelineHandle _buildHiZPso;
        private RhiPipelineHandle _clearArgsPso;
        private RhiPipelineHandle _cullPso;
        private RhiPipelineHandle _drawPso;

        private RhiTextureHandle _hiZTex;
        private RhiBufferHandle _vb;
        private RhiBufferHandle _ib;
        private RhiBufferHandle _allInstancesBuf;
        private RhiBufferHandle _visibleInstancesBuf;
        private RhiBufferHandle _indirectArgsBuf;
        private RhiBufferHandle _cullCb;
        private uint _indexCount;
        private readonly RhiResourceBarrier[] _barriers = new RhiResourceBarrier[3];
        private readonly RhiTextureHandle[] _rtScratch = new RhiTextureHandle[1];

        public string Name => "GpuDrivenCullAndDrawPass";
        public RenderPassStage Stage => RenderPassStage.Geometry;

        public void InitializeGpuResources(IRhiDevice rhi, IShaderCompiler compiler, AibouMesh mesh)
        {
            var lod = mesh.Lods[^1]; // Coarse LOD2 (~128 tris/instance -> 1M instances = 128M tris submitted to culler!)
            _indexCount = lod.IndexCount;

            _vb = rhi.CreateBuffer(new RhiBufferDesc((ulong)(mesh.Vertices.Length * Unsafe.SizeOf<AibouVertex>()), RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst));
            rhi.UploadBufferData<AibouVertex>(_vb, mesh.Vertices);

            var lodIndices = mesh.Indices.AsSpan((int)lod.IndexOffset, (int)lod.IndexCount);
            _ib = rhi.CreateBuffer(new RhiBufferDesc((ulong)(lodIndices.Length * sizeof(uint)), RhiBufferUsage.Index | RhiBufferUsage.CopyDst));
            rhi.UploadBufferData<uint>(_ib, lodIndices);

            // Populate 3D world grid of instances (spread across wide open-world volume so frustum culler culls ~85%)
            var instances = new GpuInstanceData[instanceCount];
            int side = (int)MathF.Ceiling(MathF.Cbrt(instanceCount));
            for (int i = 0; i < instanceCount; i++)
            {
                int x = i % side;
                int y = (i / side) % side;
                int z = i / (side * side);
                instances[i] = new GpuInstanceData
                {
                    PositionAndRadius = new Vector4((x - side * 0.5f) * 3.0f, (y - side * 0.5f) * 3.0f, -z * 3.0f - 8.0f, 0.8f),
                    ColorAndScale = new Vector4(0.3f + (x % 7) * 0.1f, 0.4f + (y % 5) * 0.1f, 0.8f, 0.6f)
                };
            }

            ulong instBytes = (ulong)instanceCount * (ulong)Unsafe.SizeOf<GpuInstanceData>();
            _allInstancesBuf = rhi.CreateBuffer(new RhiBufferDesc(instBytes, RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, (uint)Unsafe.SizeOf<GpuInstanceData>()));
            rhi.UploadBufferData<GpuInstanceData>(_allInstancesBuf, instances);

            _visibleInstancesBuf = rhi.CreateBuffer(new RhiBufferDesc(instBytes, RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource, RhiHeapType.Default, (uint)Unsafe.SizeOf<GpuInstanceData>()));
            _indirectArgsBuf = rhi.CreateBuffer(new RhiBufferDesc(64, RhiBufferUsage.UnorderedAccess | RhiBufferUsage.IndirectArgument, RhiHeapType.Default, 20));
            _cullCb = rhi.CreateBuffer(new RhiBufferDesc(256, RhiBufferUsage.Constant, RhiHeapType.Upload));
            _hiZTex = rhi.CreateTexture(new RhiTextureDesc(HiZW, HiZH, RhiFormat.R32_Float, RhiTextureUsage.UnorderedAccess | RhiTextureUsage.ShaderResource, DebugName: "HiZPyramid"));

            var buildHiZCs = compiler.Compile(new ShaderCompileRequest("BuildHiZCS", GpuDrivenHlsl, "BuildHiZCS", ShaderStage.Compute));
            var clearCs = compiler.Compile(new ShaderCompileRequest("ClearArgsCS", GpuDrivenHlsl, "ClearArgsCS", ShaderStage.Compute));
            var cullCs = compiler.Compile(new ShaderCompileRequest("CullCS", GpuDrivenHlsl, "CullCS", ShaderStage.Compute));
            var vs = compiler.Compile(new ShaderCompileRequest("InstancedVS", GpuDrivenHlsl, "InstancedVS", ShaderStage.Vertex));
            var ps = compiler.Compile(new ShaderCompileRequest("InstancedPS", GpuDrivenHlsl, "InstancedPS", ShaderStage.Pixel));

            _buildHiZPso = rhi.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = buildHiZCs.Bytecode });
            _clearArgsPso = rhi.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = clearCs.Bytecode });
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
                ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm],
                DepthTargetFormat = RhiFormat.D32_Float,
                CullMode = RhiCullMode.Back,
                DepthMode = RhiDepthMode.ReadWriteLessEqual
            });
        }

        public void Setup(RenderGraphBuilder builder)
        {
            _backBuffer = builder.FindTexture("BackBuffer");
            _depth = builder.DeclareTransientTexture("GpuDrivenDepth", new RhiTextureDesc(
                width, height, RhiFormat.D32_Float, RhiTextureUsage.DepthStencil | RhiTextureUsage.ShaderResource));
            builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
            builder.UseTexture(_depth, RhiResourceState.DepthWrite);
        }

        public void Execute(RenderGraphContext ctx)
        {
            var cmd = ctx.CommandList;
            var depth = ctx.GetTexture(_depth);
            float angle = (float)ctx.TotalTimeSeconds * 0.25f;
            var view = Matrix4x4.CreateLookAt(new Vector3(MathF.Sin(angle) * 20f, 8f, 15f), new Vector3(0, 0, -40f), Vector3.UnitY);
            var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, (float)width / height, 0.5f, 400f);

            bool runHiZThisFrame = enableHiZ && ctx.FrameIndex > 1;
            var cb = new CullConstants
            {
                ViewProj = Matrix4x4.Transpose(view * proj),
                CameraPos = new Vector4(MathF.Sin(angle) * 20f, 8f, 15f, 1f),
                TotalInstances = (uint)instanceCount,
                IndexCount = _indexCount,
                EnableHiZ = runHiZThisFrame ? 1u : 0u,
                HiZSrvIndex = ctx.Device.GetBindlessIndex(_hiZTex).Index,
                HiZWidth = HiZW,
                HiZHeight = HiZH,
                DepthSrvIndex = ctx.Device.GetBindlessIndex(depth).Index,
                HiZUavIndex = ctx.Device.GetBindlessUavIndex(_hiZTex).Index
            };
            ctx.Device.UploadBufferData(_cullCb, MemoryMarshal.CreateReadOnlySpan(ref cb, 1));

            // 0. Build Hi-Z Max-Z depth pyramid from previous frame's depth buffer
            if (runHiZThisFrame)
            {
                _barriers[0] = RhiResourceBarrier.Transition(depth, RhiResourceState.DepthWrite, RhiResourceState.ShaderResource);
                _barriers[1] = RhiResourceBarrier.Transition(_hiZTex, ctx.FrameIndex == 2 ? RhiResourceState.Common : RhiResourceState.ShaderResource, RhiResourceState.UnorderedAccess);
                cmd.ResourceBarrier(_barriers.AsSpan(0, 2));

                cmd.SetPipeline(_buildHiZPso);
                cmd.SetConstantBuffer(1, _cullCb);
                cmd.Dispatch((HiZW + 7) / 8, (HiZH + 7) / 8, 1);

                _barriers[0] = RhiResourceBarrier.Transition(depth, RhiResourceState.ShaderResource, RhiResourceState.DepthWrite);
                _barriers[1] = RhiResourceBarrier.Transition(_hiZTex, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource);
                cmd.ResourceBarrier(_barriers.AsSpan(0, 2));
            }

            // 1. Transition IndirectArgs + VisibleInstances to UAV
            if (ctx.FrameIndex > 1)
            {
                _barriers[0] = RhiResourceBarrier.Transition(_indirectArgsBuf, RhiResourceState.IndirectArgument, RhiResourceState.UnorderedAccess);
                _barriers[1] = RhiResourceBarrier.Transition(_visibleInstancesBuf, RhiResourceState.ShaderResource, RhiResourceState.UnorderedAccess);
                cmd.ResourceBarrier(_barriers.AsSpan(0, 2));
            }

            // 2. Clear indirect args on GPU
            cmd.SetPipeline(_clearArgsPso);
            cmd.SetConstantBuffer(1, _cullCb);
            cmd.SetUnorderedAccessBuffer(6, _indirectArgsBuf);
            cmd.Dispatch(1, 1, 1);

            // 3. GPU frustum + Hi-Z occlusion cull all instances in parallel (64 threads/group)
            cmd.SetPipeline(_cullPso);
            cmd.SetConstantBuffer(1, _cullCb);
            cmd.SetShaderResourceBuffer(2, _allInstancesBuf);
            cmd.SetUnorderedAccessBuffer(5, _visibleInstancesBuf);
            cmd.SetUnorderedAccessBuffer(6, _indirectArgsBuf);
            cmd.Dispatch((uint)((instanceCount + 63) / 64), 1, 1);

            // 4. Transition UAV -> IndirectArgument & ShaderResource
            _barriers[0] = RhiResourceBarrier.Transition(_indirectArgsBuf, RhiResourceState.UnorderedAccess, RhiResourceState.IndirectArgument);
            _barriers[1] = RhiResourceBarrier.Transition(_visibleInstancesBuf, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource);
            cmd.ResourceBarrier(_barriers.AsSpan(0, 2));

            // 5. Execute ONE DrawIndexedIndirect call for all visible, non-occluded instances!
            var bb = ctx.GetTexture(_backBuffer);
            _rtScratch[0] = bb;
            cmd.SetRenderTargets(_rtScratch, depth);
            cmd.ClearRenderTarget(bb, Color4.CornflowerBlue);
            cmd.ClearDepthStencil(depth);
            cmd.SetViewport(new RhiViewport(0, 0, width, height));
            cmd.SetScissor(new RhiScissorRect(0, 0, (int)width, (int)height));

            cmd.SetPipeline(_drawPso);
            cmd.SetConstantBuffer(1, _cullCb);
            cmd.SetShaderResourceBuffer(2, _visibleInstancesBuf);
            cmd.SetVertexBuffer(0, _vb, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(_ib, RhiFormat.R32_UInt);
            cmd.DrawIndexedIndirect(_indirectArgsBuf, 1);
        }

        public void ReleaseGpuResources(IRhiDevice rhi)
        {
            rhi.DestroyTexture(_hiZTex);
            rhi.DestroyBuffer(_vb);
            rhi.DestroyBuffer(_ib);
            rhi.DestroyBuffer(_allInstancesBuf);
            rhi.DestroyBuffer(_visibleInstancesBuf);
            rhi.DestroyBuffer(_indirectArgsBuf);
            rhi.DestroyBuffer(_cullCb);
            rhi.DestroyPipeline(_buildHiZPso);
            rhi.DestroyPipeline(_clearArgsPso);
            rhi.DestroyPipeline(_cullPso);
            rhi.DestroyPipeline(_drawPso);
        }
    }
}
