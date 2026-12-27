using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Passes;
using Aibou.RHI;
using Aibou.Shaders;

namespace Aibou.Rendering.Dispatch;

/// <summary>Builds a conservative linear-depth Hi-Z hierarchy and filters ordinary opaque draw arguments on the GPU.</summary>
internal sealed class GpuSceneVisibility : IDisposable
{
    private const uint BoundsSrv = 2;
    private const uint HiZSrv = 3;
    private const uint HiZUav = 5;
    private const uint VisibleIndicesUav = 6;
    private const int BarrierCount = 2;
    private const int MaxHiZLevels = 16;
    private const uint HiZBaseScale = 2;

    private readonly IRHIDevice _device;
    private readonly RHIBufferHandle[] _bounds;
    private readonly RHIBufferHandle[] _arguments;
    private readonly RHIBufferHandle[] _argumentUploads;
    private readonly RHIBufferHandle[] _visibilityReadback;
    private readonly RHIBufferHandle[] _hiZ;
    private readonly RHIBufferHandle[] _visibleObjectIndices;
    private readonly bool[] _argumentIsIndirect;
    private readonly RHIResourceState[] _visibleIndicesState;
    private readonly bool[] _hiZInitialized;
    private readonly RHIResourceState[] _hiZState;
    [StructLayout(LayoutKind.Sequential)]
    private struct CullRootConstants
    {
        public Matrix4x4 ViewProjection;
        public Vector4 CameraPositionNear;
        public Vector4 CameraForwardBias;
        public Vector4 Projection;
        public UInt4 Viewport;
        public UInt4 Dimensions;
        public uint CandidateOffset;
        public uint ArgumentsOffset;
        public uint HiZBaseScale;
        public uint Padding1;
    }

    private struct HiZLevelInfo
    {
        public uint Width;
        public uint Height;
        public uint Offset;
    }

    private readonly uint[] _rootConstants;
    [StructLayout(LayoutKind.Sequential)]
    private struct CandidateRecord
    {
        public Vector4 Sphere;
        public uint ObjectIndex;
        public uint ArgumentOffset;
        public uint RemapOffset;
        public uint Padding;
    }

    private readonly CandidateRecord[] _candidateScratch;
    private readonly CandidateRecord[][] _candidateCache;
    private readonly bool[][] _candidateCacheInitialized;
    private readonly RHIDrawIndexedIndirectArgs[] _argumentScratch;
    private readonly HiZLevelInfo[] _hiZLevelScratch;
    private readonly uint _maxDraws;
    private readonly uint _maxWidth;
    private readonly uint _maxHeight;
    private readonly int _frameSlots;
    private readonly bool _enabled;
    private readonly bool _readbackEnabled;
    private RHIPipelineHandle _buildPipeline;
    private RHIPipelineHandle _cullPipeline;
    private uint _levelCount;
    private uint _pixelCount;
    private int _cursor;
    private int _batchCursor;
    private int _viewCandidateStart;
    private int _viewBatchStart;
    private int _activeSlot;
    private bool _depthPyramidReady;
    private int _hiZDispatchesLastFrame;
    private int _indirectDrawsLastFrame;
    private readonly uint[] _readbackBatchCounts;
    private readonly uint[] _readbackCandidateCounts;
    private readonly bool[] _readbackPending;
    private readonly byte[][] _readbackScratch;
    private int _visibleObjectsLastFrame = -1;
    private int _candidatesLastFrame = -1;

    internal bool IsSupported => _enabled && _buildPipeline.IsValid && _cullPipeline.IsValid;
    internal bool IsEnabled => _enabled;
    internal bool HasDepthPyramid => _depthPyramidReady;
    internal int HiZDispatchesLastFrame => _hiZDispatchesLastFrame;
    internal int IndirectDrawsLastFrame => _indirectDrawsLastFrame;
    internal int VisibleObjectsLastFrame => _visibleObjectsLastFrame;
    internal int CandidatesLastFrame => _candidatesLastFrame;
    internal uint VisibleObjectIndicesBindlessIndex => _enabled && _visibleObjectIndices[_activeSlot].IsValid
        ? _device.GetBindlessIndex(_visibleObjectIndices[_activeSlot]).Index
        : 0u;

    internal GpuSceneVisibility(
        IRHIDevice device,
        RHIDeviceCapabilities capabilities,
        int maxDraws,
        uint width,
        uint height,
        bool enabled,
        bool readbackEnabled)
    {
        _device = device;
        _readbackEnabled = readbackEnabled;
        _enabled = enabled && capabilities.ShaderTarget.IsHlsl &&
            capabilities.SupportsIndirectDraw &&
            capabilities.BindlessTier >= 1 &&
            capabilities.ShaderModelMajor >= 6 &&
            capabilities.ShaderModelMinor >= 6;
        _maxDraws = checked((uint)Math.Max(1, maxDraws));
        _maxWidth = Math.Max(1u, width);
        _maxHeight = Math.Max(1u, height);
        _frameSlots = RendererResourceSet.FrameSlotCount;
        _rootConstants = _enabled
            ? new uint[Unsafe.SizeOf<CullRootConstants>() / sizeof(uint)]
            : Array.Empty<uint>();
        _hiZLevelScratch = _enabled ? new HiZLevelInfo[MaxHiZLevels] : Array.Empty<HiZLevelInfo>();
        _bounds = new RHIBufferHandle[_frameSlots];
        _arguments = new RHIBufferHandle[_frameSlots];
        _argumentUploads = new RHIBufferHandle[_frameSlots];
        _visibilityReadback = new RHIBufferHandle[_frameSlots];
        _hiZ = new RHIBufferHandle[_frameSlots];
        _visibleObjectIndices = new RHIBufferHandle[_frameSlots];
        _argumentIsIndirect = new bool[_frameSlots];
        _visibleIndicesState = new RHIResourceState[_frameSlots];
        _hiZInitialized = new bool[_frameSlots];
        _hiZState = new RHIResourceState[_frameSlots];
        _candidateScratch = _enabled ? new CandidateRecord[checked((int)_maxDraws)] : Array.Empty<CandidateRecord>();
        _candidateCache = new CandidateRecord[_frameSlots][];
        _candidateCacheInitialized = new bool[_frameSlots][];
        _argumentScratch = _enabled
            ? new RHIDrawIndexedIndirectArgs[checked((int)_maxDraws)]
            : Array.Empty<RHIDrawIndexedIndirectArgs>();
        _readbackBatchCounts = new uint[_frameSlots];
        _readbackCandidateCounts = new uint[_frameSlots];
        _readbackPending = new bool[_frameSlots];
        _readbackScratch = new byte[_frameSlots][];

        if (!_enabled)
        {
            return;
        }

        uint w = (_maxWidth + HiZBaseScale - 1u) / HiZBaseScale;
        uint h = (_maxHeight + HiZBaseScale - 1u) / HiZBaseScale;
        ulong pixelCount = 0;
        uint level = 0;
        while (level < MaxHiZLevels)
        {
            pixelCount += (ulong)w * h;
            level++;
            if (w == 1 && h == 1)
            {
                break;
            }
            w = Math.Max(1u, (w + 1u) / 2u);
            h = Math.Max(1u, (h + 1u) / 2u);
        }
        _levelCount = level;
        _pixelCount = checked((uint)pixelCount);
        ulong hiZBytes = (ulong)_pixelCount * sizeof(uint);

        for (int i = 0; i < _frameSlots; i++)
        {
            _bounds[i] = device.CreateBuffer(new RHIBufferDesc(
                (ulong)_maxDraws * (uint)Unsafe.SizeOf<CandidateRecord>(),
                RHIBufferUsage.ShaderResource,
                RHIHeapType.Upload,
                StructureStrideBytes: (uint)Unsafe.SizeOf<CandidateRecord>(),
                DebugName: $"SceneVisibilityBounds_{i}"));
            _arguments[i] = device.CreateBuffer(new RHIBufferDesc(
                (ulong)_maxDraws * (uint)Unsafe.SizeOf<RHIDrawIndexedIndirectArgs>(),
                RHIBufferUsage.UnorderedAccess | RHIBufferUsage.IndirectArgument | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                DebugName: $"SceneVisibilityArguments_{i}"));
            _argumentUploads[i] = device.CreateBuffer(new RHIBufferDesc(
                (ulong)_maxDraws * (uint)Unsafe.SizeOf<RHIDrawIndexedIndirectArgs>(),
                RHIBufferUsage.CopySrc,
                RHIHeapType.Upload,
                DebugName: $"SceneVisibilityArgumentUpload_{i}"));
            if (_readbackEnabled)
            {
                _visibilityReadback[i] = device.CreateBuffer(new RHIBufferDesc(
                    (ulong)_maxDraws * (uint)Unsafe.SizeOf<RHIDrawIndexedIndirectArgs>(),
                    RHIBufferUsage.CopyDst,
                    RHIHeapType.Readback,
                    DebugName: $"SceneVisibilityReadback_{i}"));
            }
            _hiZ[i] = device.CreateBuffer(new RHIBufferDesc(
                hiZBytes,
                RHIBufferUsage.ShaderResource | RHIBufferUsage.UnorderedAccess,
                RHIHeapType.Default,
                StructureStrideBytes: sizeof(uint),
                DebugName: $"SceneHiZ_{i}"));
            _visibleObjectIndices[i] = device.CreateBuffer(new RHIBufferDesc(
                (ulong)_maxDraws * sizeof(uint),
                RHIBufferUsage.ShaderResource | RHIBufferUsage.UnorderedAccess,
                RHIHeapType.Default,
                StructureStrideBytes: sizeof(uint),
                DebugName: $"SceneVisibleObjectIndices_{i}"));
            _candidateCache[i] = new CandidateRecord[checked((int)_maxDraws)];
            _candidateCacheInitialized[i] = new bool[checked((int)_maxDraws)];
            _readbackScratch[i] = _readbackEnabled
                ? new byte[checked((int)_maxDraws * Unsafe.SizeOf<RHIDrawIndexedIndirectArgs>())]
                : Array.Empty<byte>();
        }
    }

    internal void Initialize(IShaderCompiler compiler)
    {
        if (!_enabled)
        {
            return;
        }

        var build = SceneVisibilityShader.Module.CompileShader(
            _device, compiler, SceneVisibilityShader.Entries.BuildHiZCS, "AibouSceneHiZ");
        var cull = SceneVisibilityShader.Module.CompileShader(
            _device, compiler, SceneVisibilityShader.Entries.CullDrawsCS, "AibouSceneCull");
        _buildPipeline = _device.CreateComputePipeline(new RHIComputePipelineDesc
        {
            ComputeShaderBytecode = build.Bytecode,
            EntryPoint = "BuildHiZCS",
            DebugName = "SceneHiZBuild"
        });
        _cullPipeline = _device.CreateComputePipeline(new RHIComputePipelineDesc
        {
            ComputeShaderBytecode = cull.Bytecode,
            EntryPoint = "CullDrawsCS",
            DebugName = "SceneVisibilityCull"
        });
    }

    internal void BeginFrame(int slot)
    {
        _activeSlot = slot % _frameSlots;
        _cursor = 0;
        _batchCursor = 0;
        _viewCandidateStart = 0;
        _viewBatchStart = 0;
        _depthPyramidReady = false;
        _hiZDispatchesLastFrame = 0;
        _indirectDrawsLastFrame = 0;
    }

    internal void BuildDepthPyramid(IRHICommandList cmd, RHITextureHandle depth, uint width, uint height)
    {
        _depthPyramidReady = false;
        if (!IsSupported || width == 0 || height == 0 || width > _maxWidth || height > _maxHeight)
        {
            return;
        }

        var dims = _hiZLevelScratch;
        uint w = (width + HiZBaseScale - 1u) / HiZBaseScale;
        uint h = (height + HiZBaseScale - 1u) / HiZBaseScale;
        uint levels = 0;
        uint offset = 0;
        while (levels < _levelCount)
        {
            dims[levels] = new HiZLevelInfo { Width = w, Height = h, Offset = offset };
            offset += checked(w * h);
            levels++;
            if (w == 1 && h == 1)
            {
                break;
            }
            w = Math.Max(1u, (w + 1u) / 2u);
            h = Math.Max(1u, (h + 1u) / 2u);
        }

        var hiz = _hiZ[_activeSlot];
        Span<RHIResourceBarrier> barriers = stackalloc RHIResourceBarrier[BarrierCount];
        barriers[0] = RHIResourceBarrier.Transition(
            hiz, _hiZInitialized[_activeSlot] ? _hiZState[_activeSlot] : RHIResourceState.Common,
            RHIResourceState.UnorderedAccess);
        cmd.ResourceBarrier(barriers[..1]);

        // The depth copy is produced as a render target by the depth pre-pass.
        Span<RHIResourceBarrier> depthBarrier = stackalloc RHIResourceBarrier[1];
        depthBarrier[0] = RHIResourceBarrier.Transition(depth, RHIResourceState.RenderTarget, RHIResourceState.ShaderResource);
        cmd.ResourceBarrier(depthBarrier);

        cmd.SetPipeline(_buildPipeline);
        cmd.SetUnorderedAccessBuffer(HiZUav, hiz);
        uint depthIndex = _device.GetBindlessIndex(depth).Index;
        for (uint mip = 0; mip < levels; mip += 2)
        {
            var level = dims[mip];
            bool levelZero = mip == 0;
            if (mip > 0)
            {
                barriers[0] = RHIResourceBarrier.Transition(
                    hiz, RHIResourceState.UnorderedAccess, RHIResourceState.UnorderedAccess);
                cmd.ResourceBarrier(barriers[..1]);
            }

            var constants = new SceneVisibilityShader.HiZConstants
            {
                DepthIndex = depthIndex,
                Width = level.Width,
                Height = level.Height,
                SourceWidth = levelZero ? width : dims[mip - 1].Width,
                SourceHeight = levelZero ? height : dims[mip - 1].Height,
                SourceOffset = levelZero ? 0u : dims[mip - 1].Offset,
                DestinationOffset = level.Offset,
                LevelZero = levelZero ? 1u : 0u
            };
            MemoryMarshal.Cast<SceneVisibilityShader.HiZConstants, uint>(
                MemoryMarshal.CreateReadOnlySpan(ref constants, 1)).CopyTo(_rootConstants);
            cmd.SetRootConstants(0, _rootConstants.AsSpan(0, 8));
            // An 8x8 group writes a 16x16 tile and its 8x8 parent in the same dispatch.
            cmd.Dispatch((level.Width + 15u) / 16u, (level.Height + 15u) / 16u, 1);
            _hiZDispatchesLastFrame++;
        }

        barriers[0] = RHIResourceBarrier.Transition(hiz, RHIResourceState.UnorderedAccess, RHIResourceState.ShaderResource);
        cmd.ResourceBarrier(barriers[..1]);
        depthBarrier[0] = RHIResourceBarrier.Transition(depth, RHIResourceState.ShaderResource, RHIResourceState.RenderTarget);
        cmd.ResourceBarrier(depthBarrier);
        _hiZState[_activeSlot] = RHIResourceState.ShaderResource;
        _hiZInitialized[_activeSlot] = true;
        _depthPyramidReady = true;
    }

    internal void BeginViewQueue()
    {
        _viewCandidateStart = _cursor;
        _viewBatchStart = _batchCursor;
    }

    internal bool TryQueueDraws(
        ReadOnlySpan<Vector4> spheres,
        uint indexStart,
        uint indexCount,
        uint startObjectIndex,
        out uint batchIndex,
        out uint remapOffset)
    {
        batchIndex = 0;
        remapOffset = 0;
        if (!IsSupported || !_depthPyramidReady || spheres.IsEmpty ||
            spheres.Length > _maxDraws || _cursor + spheres.Length > _maxDraws ||
            _batchCursor >= _maxDraws)
        {
            return false;
        }

        int firstCandidate = _cursor;
        int batch = _batchCursor++;
        uint argumentOffset = checked((uint)batch * 5u);
        uint remapBase = (uint)firstCandidate;
        for (int i = 0; i < spheres.Length; i++)
        {
            _candidateScratch[firstCandidate + i] = new CandidateRecord
            {
                Sphere = spheres[i],
                ObjectIndex = startObjectIndex + (uint)i,
                ArgumentOffset = argumentOffset,
                RemapOffset = remapBase
            };
        }

        _argumentScratch[batch] = new RHIDrawIndexedIndirectArgs
        {
            IndexCountPerInstance = indexCount,
            InstanceCount = 0,
            StartIndexLocation = indexStart,
            BaseVertexLocation = 0,
            StartInstanceLocation = 0
        };

        _cursor += spheres.Length;
        batchIndex = (uint)batch;
        remapOffset = remapBase;
        return true;
    }

    internal bool DispatchQueuedDraws(
        IRHICommandList cmd,
        in RenderView view,
        in CameraState camera,
        uint renderWidth,
        uint renderHeight,
        float depthBias,
        out RHIBufferHandle arguments)
    {
        arguments = RHIBufferHandle.Invalid;
        if (!IsSupported || !_depthPyramidReady || _cursor == 0 || _batchCursor == 0)
        {
            return false;
        }

        int slot = _activeSlot;
        int candidateCount = _cursor - _viewCandidateStart;
        int batchCount = _batchCursor - _viewBatchStart;
        if (candidateCount == 0 || batchCount == 0)
        {
            return false;
        }
        uint argsStride = (uint)Unsafe.SizeOf<RHIDrawIndexedIndirectArgs>();
        ulong argumentOffsetBytes = (ulong)_viewBatchStart * argsStride;
        ulong argumentBytes = (ulong)batchCount * argsStride;
        UploadChangedCandidates(slot, _viewCandidateStart, candidateCount);
        _device.UploadBufferData(
            _argumentUploads[slot],
            _argumentScratch.AsSpan(_viewBatchStart, batchCount),
            argumentOffsetBytes);

        Matrix4x4 projection = view.Proj == default ? camera.ProjectionMatrix : view.Proj;
        uint width = Math.Max(1u, renderWidth);
        uint height = Math.Max(1u, renderHeight);
        uint level = 0;
        uint w = (width + HiZBaseScale - 1u) / HiZBaseScale;
        uint h = (height + HiZBaseScale - 1u) / HiZBaseScale;
        while (level < _levelCount)
        {
            level++;
            if (w == 1 && h == 1)
            {
                break;
            }
            w = Math.Max(1u, (w + 1u) / 2u);
            h = Math.Max(1u, (h + 1u) / 2u);
        }

        var constants = new CullRootConstants
        {
            ViewProjection = Matrix4x4.Transpose(view.ViewProj),
            CameraPositionNear = new Vector4(view.Position, Math.Max(camera.NearPlane, 0.001f)),
            CameraForwardBias = new Vector4(
                -view.View.M13, -view.View.M23, -view.View.M33, depthBias),
            Projection = new Vector4(MathF.Abs(projection.M11), MathF.Abs(projection.M22),
                camera.FarPlane, camera.ProjectionType == CameraProjectionType.Orthographic ? 1f : 0f),
            Viewport = new UInt4(
                (uint)Math.Max(0f, view.Viewport.Width > 0f ? view.Viewport.X : 0f),
                (uint)Math.Max(0f, view.Viewport.Height > 0f ? view.Viewport.Y : 0f),
                (uint)Math.Max(1f, view.Viewport.Width > 0f ? view.Viewport.Width : renderWidth),
                (uint)Math.Max(1f, view.Viewport.Height > 0f ? view.Viewport.Height : renderHeight)),
            Dimensions = new UInt4((uint)candidateCount, width, height, level),
            CandidateOffset = (uint)_viewCandidateStart,
            ArgumentsOffset = 0,
            HiZBaseScale = HiZBaseScale
        };
        MemoryMarshal.Cast<CullRootConstants, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)).CopyTo(_rootConstants);

        Span<RHIResourceBarrier> barriers = stackalloc RHIResourceBarrier[BarrierCount];
        barriers[0] = RHIResourceBarrier.Transition(_arguments[slot],
            _argumentIsIndirect[slot] ? RHIResourceState.IndirectArgument : RHIResourceState.Common,
            RHIResourceState.CopyDest);
        barriers[1] = RHIResourceBarrier.Transition(_visibleObjectIndices[slot],
            _visibleIndicesState[slot], RHIResourceState.UnorderedAccess);
        cmd.ResourceBarrier(barriers);
        cmd.CopyBuffer(_arguments[slot], argumentOffsetBytes, _argumentUploads[slot], argumentOffsetBytes, argumentBytes);
        barriers[0] = RHIResourceBarrier.Transition(_arguments[slot],
            RHIResourceState.CopyDest, RHIResourceState.UnorderedAccess);
        cmd.ResourceBarrier(barriers[..1]);

        cmd.SetPipeline(_cullPipeline);
        cmd.SetRootConstants(0, _rootConstants);
        cmd.SetShaderResourceBuffer(BoundsSrv, _bounds[slot]);
        cmd.SetShaderResourceBuffer(HiZSrv, _hiZ[slot]);
        cmd.SetUnorderedAccessBuffer(HiZUav, _arguments[slot]);
        cmd.SetUnorderedAccessBuffer(VisibleIndicesUav, _visibleObjectIndices[slot]);
        cmd.Dispatch(((uint)candidateCount + 63u) / 64u, 1, 1);

        barriers[0] = RHIResourceBarrier.Transition(_arguments[slot],
            RHIResourceState.UnorderedAccess,
            _readbackEnabled ? RHIResourceState.CopySource : RHIResourceState.IndirectArgument);
        barriers[1] = RHIResourceBarrier.Transition(_visibleObjectIndices[slot],
            RHIResourceState.UnorderedAccess, RHIResourceState.ShaderResource);
        cmd.ResourceBarrier(barriers);
        if (_readbackEnabled)
        {
            cmd.CopyBuffer(
                _visibilityReadback[slot],
                argumentOffsetBytes,
                _arguments[slot],
                argumentOffsetBytes,
                argumentBytes);
            barriers[0] = RHIResourceBarrier.Transition(
                _arguments[slot], RHIResourceState.CopySource, RHIResourceState.IndirectArgument);
            cmd.ResourceBarrier(barriers[..1]);
            _readbackBatchCounts[slot] = (uint)_batchCursor;
            _readbackCandidateCounts[slot] = (uint)_cursor;
            _readbackPending[slot] = true;
        }
        _argumentIsIndirect[slot] = true;
        _visibleIndicesState[slot] = RHIResourceState.ShaderResource;
        arguments = _arguments[slot];
        return true;
    }

    internal void RecordIndirectDraw() => _indirectDrawsLastFrame++;

    internal void CompleteReadback(int slot)
    {
        if (!_readbackEnabled || slot < 0 || slot >= _frameSlots || !_readbackPending[slot])
        {
            return;
        }

        uint batchCount = _readbackBatchCounts[slot];
        int argumentSize = Unsafe.SizeOf<RHIDrawIndexedIndirectArgs>();
        Span<byte> bytes = _readbackScratch[slot].AsSpan(0, checked((int)batchCount * argumentSize));
        if (_device.TryCopyReadbackBuffer(_visibilityReadback[slot], bytes))
        {
            uint visibleCount = 0;
            for (int i = 0; i < batchCount; i++)
            {
                visibleCount += MemoryMarshal.Read<RHIDrawIndexedIndirectArgs>(
                    bytes.Slice(i * argumentSize, argumentSize)).InstanceCount;
            }

            _visibleObjectsLastFrame = checked((int)visibleCount);
            _candidatesLastFrame = checked((int)_readbackCandidateCounts[slot]);
        }
        _readbackPending[slot] = false;
    }

    internal void FinalizeReadback(IRHICommandList cmd)
    {
        if (_readbackEnabled && _readbackPending[_activeSlot])
        {
            cmd.BarrierBufferForHostRead(_visibilityReadback[_activeSlot]);
        }
    }

    private void UploadChangedCandidates(int slot, int start, int count)
    {
        CandidateRecord[] cache = _candidateCache[slot];
        bool[] initialized = _candidateCacheInitialized[slot];
        int end = start + count;
        int dirtyStart = -1;
        for (int index = start; index < end; index++)
        {
            bool dirty = !initialized[index] ||
                !CandidateEquals(in cache[index], in _candidateScratch[index]);
            if (dirty)
            {
                cache[index] = _candidateScratch[index];
                initialized[index] = true;
                dirtyStart = dirtyStart < 0 ? index : dirtyStart;
            }
            else if (dirtyStart >= 0)
            {
                _device.UploadBufferData(
                    _bounds[slot],
                    _candidateScratch.AsSpan(dirtyStart, checked(index - dirtyStart)),
                    (ulong)dirtyStart * (uint)Unsafe.SizeOf<CandidateRecord>());
                dirtyStart = -1;
            }
        }

        if (dirtyStart >= 0)
        {
            _device.UploadBufferData(
                _bounds[slot],
                _candidateScratch.AsSpan(dirtyStart, checked(end - dirtyStart)),
                (ulong)dirtyStart * (uint)Unsafe.SizeOf<CandidateRecord>());
        }
    }

    private static bool CandidateEquals(in CandidateRecord a, in CandidateRecord b) =>
        a.Sphere == b.Sphere && a.ObjectIndex == b.ObjectIndex &&
        a.ArgumentOffset == b.ArgumentOffset && a.RemapOffset == b.RemapOffset &&
        a.Padding == b.Padding;

    public void Dispose()
    {
        foreach (var pipeline in new[] { _buildPipeline, _cullPipeline })
        {
            if (pipeline.IsValid)
            {
                _device.DestroyPipeline(pipeline);
            }
        }
        for (int i = 0; i < _frameSlots; i++)
        {
            if (_bounds[i].IsValid)
            {
                _device.DestroyBuffer(_bounds[i]);
            }
            if (_arguments[i].IsValid)
            {
                _device.DestroyBuffer(_arguments[i]);
            }
            if (_argumentUploads[i].IsValid)
            {
                _device.DestroyBuffer(_argumentUploads[i]);
            }
            if (_visibilityReadback[i].IsValid)
            {
                _device.DestroyBuffer(_visibilityReadback[i]);
            }
            if (_hiZ[i].IsValid)
            {
                _device.DestroyBuffer(_hiZ[i]);
            }
            if (_visibleObjectIndices[i].IsValid)
            {
                _device.DestroyBuffer(_visibleObjectIndices[i]);
            }
        }
    }
}
