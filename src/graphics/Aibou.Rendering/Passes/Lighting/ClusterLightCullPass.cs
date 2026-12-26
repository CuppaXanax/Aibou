using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Passes;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Builds view-space froxel cluster AABBs and deterministically culls active local lights per cluster via compute.
/// </summary>
internal sealed class ClusterLightCullPass(RendererOptions options) :
    IRenderPass, IManagedPipelinePass, IAsyncComputeRenderPass, IAsyncComputeIndependentPass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private const uint ThreadGroupSize = 64u;
    private const uint DispatchGroups = (ClusterMath.TotalClusters + ThreadGroupSize - 1u) / ThreadGroupSize;
    private const uint ComputeSrv0 = 2u;
    private const uint ComputeSrv1 = 3u;
    private const uint ComputeUav0 = 5u;
    private const uint ComputeUav1 = 6u;

    private IRhiDevice? _device;
    private RhiPipelineHandle _buildPipeline;
    private RhiPipelineHandle _cullPipeline;
    private readonly uint[] _rootConstScratch = new uint[28];
    private RhiResourceState _clusterAabbsState = RhiResourceState.Common;
    private RhiResourceState _lightGridState = RhiResourceState.Common;
    private RhiResourceState _lightIndexListState = RhiResourceState.Common;

    /// <inheritdoc />
    public string Name => "ClusterLightCullPass";
    public bool RunsOnAsyncCompute => options.EnableClusteredLighting && _buildPipeline.IsValid && _cullPipeline.IsValid;
    public bool CanRecordConcurrently => true;

    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Shadow;

    /// <inheritdoc />
    public int Order => int.MinValue;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
    }

    /// <inheritdoc />
    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RhiDevice;
        _device = device;

        if (renderer.EffectiveCapabilities.ShaderModelMajor < 6)
        {
            return;
        }

        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var oldBuild = _buildPipeline;
        var oldCull = _cullPipeline;

        var buildCs = ClusterBuildShader.Module.CompileShader(
            device, compiler, ClusterBuildShader.Entries.ClusterBuildCS, "AibouClusterBuildCS");
        _buildPipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = buildCs.Bytecode,
            EntryPoint = "ClusterBuildCS",
            DebugName = "ClusterBuildCSO"
        });

        var cullCs = ClusterCullShader.Module.CompileShader(
            device, compiler, ClusterCullShader.Entries.ClusterCullCS, "AibouClusterCullCS");
        _cullPipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = cullCs.Bytecode,
            EntryPoint = "ClusterCullCS",
            DebugName = "ClusterCullCSO"
        });

        if (oldBuild.IsValid)
        {
            device.DestroyPipeline(oldBuild);
        }

        if (oldCull.IsValid)
        {
            device.DestroyPipeline(oldCull);
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        var draws = ctx.Renderer.Draws;
        if (!options.EnableClusteredLighting ||
            !_buildPipeline.IsValid ||
            !_cullPipeline.IsValid ||
            !draws.ClusterAabbsBuffer.IsValid ||
            !draws.LightGridBuffer.IsValid ||
            !draws.ClusterLightIndexBuffer.IsValid ||
            !draws.CurrentLocalLightsBuffer.IsValid)
        {
            draws.ClusteredLightingReady = false;
            return;
        }

        ref readonly var cam = ref ctx.Scene.Camera;
        if (!Matrix4x4.Invert(cam.ProjectionMatrix, out Matrix4x4 invProj))
        {
            draws.ClusteredLightingReady = false;
            return;
        }

        ClusterMath.ComputeZParams(
            cam.NearPlane,
            cam.FarPlane,
            options.ClusterMaxDistance,
            out float clusterNear,
            out float clusterFar,
            out float sliceScale,
            out float sliceBias);

        var cmd = ctx.CommandList;
        Span<RhiResourceBarrier> preBarriers =
        [
            RhiResourceBarrier.Transition(draws.ClusterAabbsBuffer, _clusterAabbsState, RhiResourceState.UnorderedAccess),
            RhiResourceBarrier.Transition(draws.LightGridBuffer, _lightGridState, RhiResourceState.UnorderedAccess),
            RhiResourceBarrier.Transition(draws.ClusterLightIndexBuffer, _lightIndexListState, RhiResourceState.UnorderedAccess)
        ];
        cmd.ResourceBarrier(preBarriers);
        _clusterAabbsState = RhiResourceState.UnorderedAccess;
        _lightGridState = RhiResourceState.UnorderedAccess;
        _lightIndexListState = RhiResourceState.UnorderedAccess;

        // 1. Build view-space cluster AABBs
        cmd.SetPipeline(_buildPipeline);
        var buildRc = new ClusterBuildRootConstants
        {
            InvProj = Matrix4x4.Transpose(invProj),
            ZParams = new Vector4(sliceScale, sliceBias, clusterNear, clusterFar),
            Dims = new UInt4(ClusterMath.GridX, ClusterMath.GridY, ClusterMath.GridZ, ClusterMath.TotalClusters),
            CameraNear = MathF.Max(cam.NearPlane, 0.001f),
            CameraFar = MathF.Max(cam.FarPlane, clusterFar)
        };
        MemoryMarshal.Cast<ClusterBuildRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref buildRc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 28));
        cmd.SetUnorderedAccessBuffer(ComputeUav0, draws.ClusterAabbsBuffer);
        cmd.Dispatch(DispatchGroups, 1u, 1u);

        Span<RhiResourceBarrier> midBarriers =
        [
            RhiResourceBarrier.Transition(draws.ClusterAabbsBuffer, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource)
        ];
        cmd.ResourceBarrier(midBarriers);
        _clusterAabbsState = RhiResourceState.ShaderResource;

        // 2. Deterministically cull active local lights into the cluster grid and packed index list
        cmd.SetPipeline(_cullPipeline);
        var cullRc = new ClusterCullRootConstants
        {
            View = Matrix4x4.Transpose(cam.ViewMatrix),
            Dims = new UInt4((uint)ctx.Renderer.LightingBuilder.LocalLightCount, 0u, 0u, ClusterMath.TotalClusters)
        };
        MemoryMarshal.Cast<ClusterCullRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref cullRc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 20));
        cmd.SetShaderResourceBuffer(ComputeSrv0, draws.ClusterAabbsBuffer);
        cmd.SetShaderResourceBuffer(ComputeSrv1, draws.CurrentLocalLightsBuffer);
        cmd.SetUnorderedAccessBuffer(ComputeUav0, draws.LightGridBuffer);
        cmd.SetUnorderedAccessBuffer(ComputeUav1, draws.ClusterLightIndexBuffer);
        cmd.Dispatch(DispatchGroups, 1u, 1u);

        Span<RhiResourceBarrier> postBarriers =
        [
            RhiResourceBarrier.Transition(draws.LightGridBuffer, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource),
            RhiResourceBarrier.Transition(draws.ClusterLightIndexBuffer, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource)
        ];
        cmd.ResourceBarrier(postBarriers);
        _lightGridState = RhiResourceState.ShaderResource;
        _lightIndexListState = RhiResourceState.ShaderResource;

        draws.ClusteredLightingReady = true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_device is not { } device)
        {
            return;
        }

        if (_buildPipeline.IsValid)
        {
            device.DestroyPipeline(_buildPipeline);
        }

        if (_cullPipeline.IsValid)
        {
            device.DestroyPipeline(_cullPipeline);
        }

        _buildPipeline = RhiPipelineHandle.Invalid;
        _cullPipeline = RhiPipelineHandle.Invalid;
        _device = null;
    }
}
