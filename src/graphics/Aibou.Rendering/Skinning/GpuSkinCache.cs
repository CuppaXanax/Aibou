using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Deformation;
using Aibou.Content.Assets;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Passes;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Rendering.Skinning;

/// <summary>
/// Manages a ring-buffered GPU compute skin cache that evaluates morph targets and variable-count skeletal skinning
/// once per unique deformed <c>(DeformationHandle, MeshId)</c> pair per frame with zero steady-state managed allocations.
/// </summary>
internal sealed class GpuSkinCache : IDisposable
{
    private const uint VerticesPerGroup = 64u;
    private const uint MaxVerticesPerDispatch = 65_535u * VerticesPerGroup;
    internal static uint MaxVertexCapacity => uint.MaxValue / (uint)Unsafe.SizeOf<AibouVertex>();
    private const uint RootSlotSrcVertices = 2u;    // t0, space0
    private const uint RootSlotBoneMatrices = 3u;   // t1, space0
    private const uint RootSlotMorphDeltas = 9u;    // t2, space0
    private const uint RootSlotPreviousBones = 10u; // t3, space0
    private const uint RootSlotDstVertices = 5u;    // u0, space0
    private const uint RootSlotSkinInfluences = RootSlots.SkinInfluences;

    private readonly IRhiDevice _device;
    private readonly IShaderCompiler _compiler;
    private readonly uint _vertexCapacity;
    private readonly MeshFirstUsePolicy _meshFirstUse;
    private readonly RhiBufferHandle[] _cacheBuffers = new RhiBufferHandle[RendererResourceSet.FrameSlotCount];
    private readonly RhiResourceState[] _bufferStates = new RhiResourceState[RendererResourceSet.FrameSlotCount];
    private readonly Dictionary<(uint DeformationId, uint MeshId), uint> _vertexOffsets;

    private RhiPipelineHandle _pipeline;
    private int _currentSlot;
    private uint _vertexCursor;
    private bool _initialized;

    internal bool IsEnabled => _initialized && _pipeline.IsValid;
    internal int CachedMeshCountLastFrame => _vertexOffsets.Count;
    internal uint CachedVertexCountLastFrame { get; private set; }
    internal int CapacityFallbacksLastFrame { get; private set; }

    internal GpuSkinCache(IRhiDevice device, IShaderCompiler compiler, uint vertexCapacity, MeshFirstUsePolicy meshFirstUse, int sceneCapacity)
    {
        _device = device;
        _compiler = compiler;
        _vertexCapacity = vertexCapacity;
        // Each cached pair consumes at least one staged instance and one vertex.
        _vertexOffsets = new((int)System.Math.Min((uint)sceneCapacity, vertexCapacity));
        _meshFirstUse = meshFirstUse;
    }

    internal void Initialize()
    {
        if (_initialized || _device.Capabilities.ShaderModelMajor < 6)
        {
            return;
        }

        ShaderLanguage lang = _device.ShaderTarget.IsWgsl ? ShaderLanguage.Wgsl : ShaderLanguage.Hlsl;
        if (!SkinCacheComputeShader.Module.TryGetArtifact(lang, out GeneratedShaderArtifact? artifact))
        {
            return;
        }

        ShaderCompileResult compiled = _compiler.Compile(new ShaderCompileRequest(
            "AibouSkinCacheCS",
            artifact.Source,
            "SkinCacheCS",
            ShaderStage.Compute));
        if (compiled.Bytecode.Length == 0)
        {
            return;
        }

        _pipeline = _device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = compiled.Bytecode,
            EntryPoint = "SkinCacheCS",
            DebugName = "AibouSkinCacheCSO"
        });

        uint stride = (uint)Unsafe.SizeOf<AibouVertex>();
        ulong bufferBytes = (ulong)_vertexCapacity * stride;
        for (int i = 0; i < _cacheBuffers.Length; i++)
        {
            _cacheBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                bufferBytes,
                RhiBufferUsage.Vertex | RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource,
                RhiHeapType.Default,
                StructureStrideBytes: stride,
                DebugName: $"GpuSkinCache_{i}"));
            _bufferStates[i] = RhiResourceState.Common;
        }

        _initialized = true;
    }

    internal void BeginFrame(int frameSlot)
    {
        _currentSlot = frameSlot;
        _vertexOffsets.Clear();
        _vertexCursor = 0;
        CachedVertexCountLastFrame = 0;
        CapacityFallbacksLastFrame = 0;
    }

    internal void DispatchFrame(
        IRhiCommandList cmd,
        RenderScene scene,
        FrameObjectUploader frame,
        BonePaletteAllocator bones,
        GpuResourceUploader uploader)
    {
        if (!IsEnabled)
        {
            return;
        }

        RhiBufferHandle dstBuf = _cacheBuffers[_currentSlot];
        if (!dstBuf.IsValid)
        {
            return;
        }

        var instances = scene.GetInstancesSpan();
        bool transitionedToUav = false;

        for (int s = 0; s < frame.StagedInstanceCount; s++)
        {
            int i = frame.GetStagedInstanceIndex(s);
            ref readonly var inst = ref instances[i];
            if (!inst.Active || !inst.Deformation.IsValid)
            {
                continue;
            }

            var key = (inst.Deformation.Value, inst.Mesh.Id);
            if (_vertexOffsets.ContainsKey(key))
            {
                continue;
            }

            ref readonly var obj = ref frame.GetStagedObject(s);
            if (obj.BoneBaseIndex == uint.MaxValue || (obj.BoneCount == 0 && obj.ActiveMorphCount == 0))
            {
                continue;
            }

            AibouMesh mesh = frame.GetStagedResolved(i).Mesh;
            uint vertCount = (uint)mesh.Vertices.Length;
            if (vertCount == 0)
            {
                continue;
            }

            if (vertCount > _vertexCapacity - _vertexCursor || vertCount > MaxVerticesPerDispatch)
            {
                CapacityFallbacksLastFrame++;
                continue;
            }

            if (_meshFirstUse == MeshFirstUsePolicy.Immediate)
            {
                uploader.EnsureMeshUploaded(inst.Mesh.Id, mesh);
            }

            bool meshReady = _meshFirstUse == MeshFirstUsePolicy.QueuedOnly
                ? uploader.TryGetCurrentUploadedMesh(inst.Mesh.Id, out GpuMeshRecord gpuMesh)
                : uploader.TryGetUploadedMesh(inst.Mesh.Id, out gpuMesh);
            if (!meshReady || !gpuMesh.VertexBuffer.IsValid)
            {
                continue;
            }

            if (!transitionedToUav)
            {
                RhiResourceState prev = _bufferStates[_currentSlot];
                if (prev != RhiResourceState.UnorderedAccess)
                {
                    Span<RhiResourceBarrier> toUav = [RhiResourceBarrier.Transition(dstBuf, prev, RhiResourceState.UnorderedAccess)];
                    cmd.ResourceBarrier(toUav);
                    _bufferStates[_currentSlot] = RhiResourceState.UnorderedAccess;
                }
                cmd.SetPipeline(_pipeline);
                cmd.SetShaderResourceBuffer(RootSlotBoneMatrices, bones.CurrentBuffer);
                cmd.SetShaderResourceBuffer(RootSlotPreviousBones, bones.PreviousBuffer);
                cmd.SetShaderResourceBuffer(RootSlots.ObjectData, frame.CurrentObjectBuffer);
                cmd.SetUnorderedAccessBuffer(RootSlotDstVertices, dstBuf);
                transitionedToUav = true;
            }

            uint dstOffset = _vertexCursor;
            _vertexCursor += vertCount;
            _vertexOffsets.Add(key, dstOffset);

            var constants = new SkinCacheConstants
            {
                VertexCount = vertCount,
                ObjectIndex = (uint)s,
                DstVertexOffset = dstOffset,
                MorphVertexCount = gpuMesh.MorphVertexCount,
            };
            cmd.SetRootConstants(0, MemoryMarshal.Cast<SkinCacheConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref constants, 1)));
            cmd.SetShaderResourceBuffer(RootSlotSrcVertices, gpuMesh.VertexBuffer);
            cmd.SetShaderResourceBuffer(RootSlotMorphDeltas, gpuMesh.MorphDeltaBuffer);
            cmd.SetShaderResourceBuffer(RootSlotSkinInfluences, gpuMesh.SkinInfluenceBuffer);
            uint groups = (vertCount + VerticesPerGroup - 1u) / VerticesPerGroup;
            cmd.Dispatch(groups, 1u, 1u);
        }

        if (transitionedToUav)
        {
            Span<RhiResourceBarrier> toVb = [RhiResourceBarrier.Transition(dstBuf, RhiResourceState.UnorderedAccess, RhiResourceState.VertexAndConstantBuffer)];
            cmd.ResourceBarrier(toVb);
            _bufferStates[_currentSlot] = RhiResourceState.VertexAndConstantBuffer;
        }

        CachedVertexCountLastFrame = _vertexCursor;
    }

    internal bool TryGetCachedVertexBuffer(
        DeformationHandle deformation,
        uint meshId,
        out RhiBufferHandle vertexBuffer,
        out uint byteOffset)
    {
        if (!IsEnabled || !deformation.IsValid || !_vertexOffsets.TryGetValue((deformation.Value, meshId), out uint offset))
        {
            vertexBuffer = RhiBufferHandle.Invalid;
            byteOffset = 0;
            return false;
        }

        vertexBuffer = _cacheBuffers[_currentSlot];
        byteOffset = offset * (uint)Unsafe.SizeOf<AibouVertex>();
        return true;
    }

    public void Dispose()
    {
        if (_pipeline.IsValid)
        {
            _device.DestroyPipeline(_pipeline);
            _pipeline = RhiPipelineHandle.Invalid;
        }

        for (int i = 0; i < _cacheBuffers.Length; i++)
        {
            if (_cacheBuffers[i].IsValid)
            {
                _device.DestroyBuffer(_cacheBuffers[i]);
                _cacheBuffers[i] = RhiBufferHandle.Invalid;
            }
        }

        _initialized = false;
    }
}
