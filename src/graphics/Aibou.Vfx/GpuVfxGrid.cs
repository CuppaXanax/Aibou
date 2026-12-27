using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Vfx;

/// <summary>Double-buffered 2D/3D GPU grid storing one <see cref="Float4"/> per cell (X fastest) with explicit ping-pong transitions.</summary>
public sealed class GpuVfxGrid : IDisposable
{
    private readonly IRhiDevice _device;
    private readonly VfxMemoryBudget? _budget;
    private readonly VfxMemoryBudgetReservation? _reservation;
    private readonly VfxMemoryEstimate _estimate;
    private RhiBufferHandle _current;
    private RhiBufferHandle _next;
    private RhiResourceState _currentState = RhiResourceState.Common;
    private RhiResourceState _nextState = RhiResourceState.Common;
    private bool _writing;

    /// <summary>Allocate a double-buffered GPU grid with optional initial cell values (X fastest, <see cref="Float4"/> per cell).</summary>
    public GpuVfxGrid(IRhiDevice device, int width, int height, int depth, ReadOnlySpan<Float4> initial)
        : this(device, width, height, depth, initial, null)
    {
    }

    /// <summary>Reserve both buffers and charge each write pass for its estimated input reads and one output per cell.</summary>
    public GpuVfxGrid(IRhiDevice device, int width, int height, int depth, ReadOnlySpan<Float4> initial,
        VfxMemoryBudget? budget, int readsPerCell = 1)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        int cellCount = checked(width * height * depth);
        if (!initial.IsEmpty && initial.Length != cellCount)
        {
            throw new ArgumentException("Initial data length must match width * height * depth.", nameof(initial));
        }

        _device = device;
        Width = width;
        Height = height;
        Depth = depth;
        _estimate = VfxMemoryEstimate.ForGrid(width, height, depth, readsPerCell);
        _budget = budget;
        var desc = new RhiBufferDesc(
            _estimate.BytesWrittenPerDispatch,
            RhiBufferUsage.ShaderResource | RhiBufferUsage.UnorderedAccess | RhiBufferUsage.CopySrc | RhiBufferUsage.CopyDst,
            RhiHeapType.Default,
            16);

        _reservation = budget?.Reserve(_estimate);
        try
        {
            _current = device.CreateBuffer(desc);
            _next = device.CreateBuffer(desc);
            if (!initial.IsEmpty)
            {
                device.UploadBufferData(_current, initial);
            }
            else
            {
                UploadZeroes(device, _current, cellCount);
            }
        }
        catch
        {
            if (_next.IsValid)
            {
                device.DestroyBuffer(_next);
                _next = default;
            }
            if (_current.IsValid)
            {
                device.DestroyBuffer(_current);
                _current = default;
            }
            _reservation?.Dispose();
            throw;
        }
    }

    /// <summary>Number of X cells.</summary>
    public int Width { get; }

    /// <summary>Number of Y cells.</summary>
    public int Height { get; }

    /// <summary>Number of Z cells (1 for 2D grids).</summary>
    public int Depth { get; }

    /// <summary>Current readable grid buffer (<see cref="RhiResourceState.ShaderResource"/>).</summary>
    public RhiBufferHandle Current => _current;

    /// <summary>Back buffer (<see cref="RhiResourceState.ShaderResource"/> outside <see cref="BeginWrite"/>/<see cref="EndWrite"/>, <see cref="RhiResourceState.UnorderedAccess"/> during a write).</summary>
    public RhiBufferHandle Next => _next;

    /// <summary>Bind the latest completed simulation field for world-space sampling without a copy.</summary>
    public void Bind(IRhiCommandList commands, Vector3 origin, float spacing, uint bufferGroup, uint bufferSlot,
        uint constantsGroup, uint constantsSlot)
    {
        ObjectDisposedException.ThrowIf(!_current.IsValid, this);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spacing);
        if (!float.IsFinite(spacing))
        {
            throw new ArgumentOutOfRangeException(nameof(spacing));
        }
        if (_currentState != RhiResourceState.ShaderResource)
        {
            commands.ResourceBarrier([RhiResourceBarrier.Transition(_current, _currentState, RhiResourceState.ShaderResource)]);
            _currentState = RhiResourceState.ShaderResource;
        }
        GpuVfxGrid3D.BindField(commands, _current, new VfxGrid3DInfo
        {
            OriginSpacing = new Float4(origin.X, origin.Y, origin.Z, spacing),
            Dimensions = new UInt4((uint)Width, (uint)Height, (uint)Depth, 0)
        }, bufferGroup, bufferSlot, constantsGroup, constantsSlot);
    }

    internal void BindCurrent(IRhiCommandList commands, uint group, uint slot)
    {
        ObjectDisposedException.ThrowIf(!_current.IsValid, this);
        ArgumentNullException.ThrowIfNull(commands);
        if (_currentState != RhiResourceState.ShaderResource)
        {
            commands.ResourceBarrier([RhiResourceBarrier.Transition(_current, _currentState, RhiResourceState.ShaderResource)]);
            _currentState = RhiResourceState.ShaderResource;
        }
        commands.SetShaderBuffer(group, slot, RhiBindingKind.ReadOnlyStorageBuffer, _current);
    }

    /// <summary>Transition <see cref="Next"/> to <see cref="RhiResourceState.UnorderedAccess"/> for compute writes while keeping <see cref="Current"/> readable.</summary>
    public void BeginWrite(IRhiCommandList commands)
    {
        ObjectDisposedException.ThrowIf(!_current.IsValid, this);
        ArgumentNullException.ThrowIfNull(commands);
        if (_writing)
        {
            throw new InvalidOperationException("BeginWrite has already been called without a matching EndWrite.");
        }

        _budget?.RecordDispatch(_estimate, _device.CurrentFrameIndex);
        if (_currentState != RhiResourceState.ShaderResource)
        {
            commands.ResourceBarrier([
                RhiResourceBarrier.Transition(_current, _currentState, RhiResourceState.ShaderResource),
                RhiResourceBarrier.Transition(_next, _nextState, RhiResourceState.UnorderedAccess)
            ]);
            _currentState = RhiResourceState.ShaderResource;
        }
        else
        {
            commands.ResourceBarrier([
                RhiResourceBarrier.Transition(_next, _nextState, RhiResourceState.UnorderedAccess)
            ]);
        }

        _nextState = RhiResourceState.UnorderedAccess;
        _writing = true;
    }

    /// <summary>Transition <see cref="Next"/> back to <see cref="RhiResourceState.ShaderResource"/> and swap <see cref="Current"/> and <see cref="Next"/>.</summary>
    public void EndWrite(IRhiCommandList commands)
    {
        ObjectDisposedException.ThrowIf(!_current.IsValid, this);
        ArgumentNullException.ThrowIfNull(commands);
        if (!_writing)
        {
            throw new InvalidOperationException("EndWrite requires a preceding BeginWrite.");
        }

        commands.ResourceBarrier([
            RhiResourceBarrier.Transition(_next, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource)
        ]);
        _nextState = RhiResourceState.ShaderResource;
        (_current, _next) = (_next, _current);
        (_currentState, _nextState) = (_nextState, _currentState);
        _writing = false;
    }

    /// <summary>Record one or more ping-pong compute steps using a generated <see cref="AibouGridAttribute"/> pipeline.</summary>
    public void Dispatch(IRhiCommandList commands, RhiPipelineHandle pipeline, VfxGridFrame frame, int steps = 1)
    {
        ObjectDisposedException.ThrowIf(!_current.IsValid, this);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        if (!pipeline.IsValid)
        {
            throw new ArgumentException("Provide a valid compute pipeline handle.", nameof(pipeline));
        }

        uint groupsX = ((uint)Width + 7u) / 8u;
        uint groupsY = ((uint)Height + 7u) / 8u;
        uint groupsZ = (uint)Depth;

        for (int i = 0; i < steps; i++)
        {
            VfxGridFrame stepFrame = frame;
            stepFrame.Width = (uint)Width;
            stepFrame.Height = (uint)Height;
            stepFrame.Depth = (uint)Depth;
            stepFrame.Time = frame.Time + i * frame.DeltaTime;

            BeginWrite(commands);
            commands.SetPipeline(pipeline);
            commands.SetShaderConstants(0, 0, MemoryMarshal.Cast<VfxGridFrame, uint>(MemoryMarshal.CreateReadOnlySpan(ref stepFrame, 1)));
            commands.SetShaderBuffer(0, 1, RhiBindingKind.ReadOnlyStorageBuffer, _current);
            commands.SetShaderBuffer(0, 2, RhiBindingKind.ReadWriteStorageBuffer, _next);
            commands.Dispatch(groupsX, groupsY, groupsZ);
            EndWrite(commands);
        }
    }

    /// <summary>Release both GPU grid buffers after all recorded work using the grid has completed.</summary>
    public void Dispose()
    {
        if (_current.IsValid)
        {
            _device.DestroyBuffer(_current);
            _current = default;
        }
        if (_next.IsValid)
        {
            _device.DestroyBuffer(_next);
            _next = default;
        }
        _reservation?.Dispose();
        _writing = false;
    }

    private static void UploadZeroes(IRhiDevice device, RhiBufferHandle buffer, int cellCount)
    {
        const int ChunkCells = 1024;
        Span<Float4> chunk = stackalloc Float4[Math.Min(cellCount, ChunkCells)];
        chunk.Clear();
        int offsetCells = 0;
        while (offsetCells < cellCount)
        {
            int count = Math.Min(chunk.Length, cellCount - offsetCells);
            device.UploadBufferData<Float4>(buffer, chunk[..count], (ulong)offsetCells * 16UL);
            offsetCells += count;
        }
    }
}
