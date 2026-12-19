using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content.Assets;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Passes;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Rendering.Skinning;

/// <summary>
/// Manages a ring-buffered GPU compute skin cache that evaluates morph targets and 4-bone skeletal skinning
/// once per unique deformed <c>(DeformationHandle, MeshId)</c> pair per frame with zero steady-state managed allocations.
/// </summary>
internal sealed class GpuSkinCache : IDisposable
{
    private const int MaxEntriesPerFrame = 2048;
    private const uint RootSlotSrcVertices = 2u;    // t0, space0
    private const uint RootSlotBoneMatrices = 3u;   // t1, space0
    private const uint RootSlotMorphDeltas = 9u;    // t2, space0
    private const uint RootSlotPreviousBones = 10u; // t3, space0
    private const uint RootSlotDstVertices = 5u;    // u0, space0

    private struct CacheEntry
    {
        public uint DeformationId;
        public uint MeshId;
        public uint VertexOffset;
        public uint VertexCount;
    }

    private readonly IRhiDevice _device;
    private readonly IShaderCompiler _compiler;
    private readonly uint _vertexCapacity;
    private readonly MeshFirstUsePolicy _meshFirstUse;
    private readonly RhiBufferHandle[] _cacheBuffers = new RhiBufferHandle[3];
    private readonly RhiResourceState[] _bufferStates = new RhiResourceState[3];
    private readonly CacheEntry[] _entries = new CacheEntry[MaxEntriesPerFrame];

    private RhiPipelineHandle _pipeline;
    private int _currentSlot;
    private int _entryCount;
    private uint _vertexCursor;
    private bool _initialized;

    internal bool IsEnabled => _initialized && _pipeline.IsValid;
    internal int CachedMeshCountLastFrame { get; private set; }
    internal uint CachedVertexCountLastFrame { get; private set; }

    internal GpuSkinCache(IRhiDevice device, IShaderCompiler compiler, uint vertexCapacity, MeshFirstUsePolicy meshFirstUse)
    {
        _device = device;
        _compiler = compiler;
        _vertexCapacity = System.Math.Max(1024u, vertexCapacity);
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
        for (int i = 0; i < 3; i++)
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
        _entryCount = 0;
        _vertexCursor = 0;
        CachedMeshCountLastFrame = 0;
        CachedVertexCountLastFrame = 0;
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

            if (_entryCount >= MaxEntriesPerFrame)
            {
                break;
            }

            if (FindEntry(inst.Deformation.Value, inst.Mesh.Id) >= 0)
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
            if (vertCount == 0 || vertCount > _vertexCapacity - _vertexCursor || vertCount > 65535u * 64u)
            {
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
            _entries[_entryCount++] = new CacheEntry
            {
                DeformationId = inst.Deformation.Value,
                MeshId = inst.Mesh.Id,
                VertexOffset = dstOffset,
                VertexCount = vertCount,
            };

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
            uint groups = (vertCount + 63u) / 64u;
            cmd.Dispatch(groups, 1u, 1u);
        }

        if (transitionedToUav)
        {
            Span<RhiResourceBarrier> toVb = [RhiResourceBarrier.Transition(dstBuf, RhiResourceState.UnorderedAccess, RhiResourceState.VertexAndConstantBuffer)];
            cmd.ResourceBarrier(toVb);
            _bufferStates[_currentSlot] = RhiResourceState.VertexAndConstantBuffer;
        }

        CachedMeshCountLastFrame = _entryCount;
        CachedVertexCountLastFrame = _vertexCursor;
    }

    internal bool TryGetCachedVertexBuffer(
        DeformationHandle deformation,
        uint meshId,
        out RhiBufferHandle vertexBuffer,
        out uint byteOffset)
    {
        if (!IsEnabled || !deformation.IsValid || _entryCount == 0)
        {
            vertexBuffer = RhiBufferHandle.Invalid;
            byteOffset = 0;
            return false;
        }

        int idx = FindEntry(deformation.Value, meshId);
        if (idx < 0)
        {
            vertexBuffer = RhiBufferHandle.Invalid;
            byteOffset = 0;
            return false;
        }

        vertexBuffer = _cacheBuffers[_currentSlot];
        byteOffset = _entries[idx].VertexOffset * (uint)Unsafe.SizeOf<AibouVertex>();
        return true;
    }

    private int FindEntry(uint deformationId, uint meshId)
    {
        for (int i = 0; i < _entryCount; i++)
        {
            if (_entries[i].DeformationId == deformationId && _entries[i].MeshId == meshId)
            {
                return i;
            }
        }

        return -1;
    }

    public void Dispose()
    {
        if (_pipeline.IsValid)
        {
            _device.DestroyPipeline(_pipeline);
            _pipeline = RhiPipelineHandle.Invalid;
        }

        for (int i = 0; i < 3; i++)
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
