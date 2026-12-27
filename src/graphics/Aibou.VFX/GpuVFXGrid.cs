using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.RHI;
using Aibou.Shaders;

namespace Aibou.VFX;

/// <summary>Double-buffered 2D/3D GPU grid storing one <see cref="Float4"/> per cell (X fastest) with explicit ping-pong transitions.</summary>
public sealed class GpuVFXGrid : IDisposable
{
    private readonly IRHIDevice _device;
    private readonly VFXMemoryBudget? _budget;
    private readonly VFXMemoryBudgetReservation? _reservation;
    private readonly VFXMemoryEstimate _estimate;
    private RHIBufferHandle _current;
    private RHIBufferHandle _next;
    private RHIResourceState _currentState = RHIResourceState.Common;
    private RHIResourceState _nextState = RHIResourceState.Common;
    private bool _writing;

    /// <summary>Allocate a double-buffered GPU grid with optional initial cell values (X fastest, <see cref="Float4"/> per cell).</summary>
    public GpuVFXGrid(IRHIDevice device, int width, int height, int depth, ReadOnlySpan<Float4> initial)
        : this(device, width, height, depth, initial, null)
    {
    }

    /// <summary>Reserve both buffers and charge each write pass for its estimated input reads and one output per cell.</summary>
    public GpuVFXGrid(IRHIDevice device, int width, int height, int depth, ReadOnlySpan<Float4> initial,
        VFXMemoryBudget? budget, int readsPerCell = 1)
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
        _estimate = VFXMemoryEstimate.ForGrid(width, height, depth, readsPerCell);
        _budget = budget;
        var desc = new RHIBufferDesc(
            _estimate.BytesWrittenPerDispatch,
            RHIBufferUsage.ShaderResource | RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopySrc | RHIBufferUsage.CopyDst,
            RHIHeapType.Default,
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

    /// <summary>Current readable grid buffer (<see cref="RHIResourceState.ShaderResource"/>).</summary>
    public RHIBufferHandle Current => _current;

    /// <summary>Back buffer (<see cref="RHIResourceState.ShaderResource"/> outside <see cref="BeginWrite"/>/<see cref="EndWrite"/>, <see cref="RHIResourceState.UnorderedAccess"/> during a write).</summary>
    public RHIBufferHandle Next => _next;

    /// <summary>Bind the latest completed simulation field for world-space sampling without a copy.</summary>
    public void Bind(IRHICommandList commands, Vector3 origin, float spacing, uint bufferGroup, uint bufferSlot,
        uint constantsGroup, uint constantsSlot)
    {
        ObjectDisposedException.ThrowIf(!_current.IsValid, this);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spacing);
        if (!float.IsFinite(spacing))
        {
            throw new ArgumentOutOfRangeException(nameof(spacing));
        }
        if (_currentState != RHIResourceState.ShaderResource)
        {
            commands.ResourceBarrier([RHIResourceBarrier.Transition(_current, _currentState, RHIResourceState.ShaderResource)]);
            _currentState = RHIResourceState.ShaderResource;
        }
        GpuVFXGrid3D.BindField(commands, _current, new VFXGrid3DInfo
        {
            OriginSpacing = new Float4(origin.X, origin.Y, origin.Z, spacing),
            Dimensions = new UInt4((uint)Width, (uint)Height, (uint)Depth, 0)
        }, bufferGroup, bufferSlot, constantsGroup, constantsSlot);
    }

    internal void BindCurrent(IRHICommandList commands, uint group, uint slot)
    {
        ObjectDisposedException.ThrowIf(!_current.IsValid, this);
        ArgumentNullException.ThrowIfNull(commands);
        if (_currentState != RHIResourceState.ShaderResource)
        {
            commands.ResourceBarrier([RHIResourceBarrier.Transition(_current, _currentState, RHIResourceState.ShaderResource)]);
            _currentState = RHIResourceState.ShaderResource;
        }
        commands.SetShaderBuffer(group, slot, RHIBindingKind.ReadOnlyStorageBuffer, _current);
    }

    /// <summary>Transition <see cref="Next"/> to <see cref="RHIResourceState.UnorderedAccess"/> for compute writes while keeping <see cref="Current"/> readable.</summary>
    public void BeginWrite(IRHICommandList commands)
    {
        ObjectDisposedException.ThrowIf(!_current.IsValid, this);
        ArgumentNullException.ThrowIfNull(commands);
        if (_writing)
        {
            throw new InvalidOperationException("BeginWrite has already been called without a matching EndWrite.");
        }

        _budget?.RecordDispatch(_estimate, _device.CurrentFrameIndex);
        if (_currentState != RHIResourceState.ShaderResource)
        {
            commands.ResourceBarrier([
                RHIResourceBarrier.Transition(_current, _currentState, RHIResourceState.ShaderResource),
                RHIResourceBarrier.Transition(_next, _nextState, RHIResourceState.UnorderedAccess)
            ]);
            _currentState = RHIResourceState.ShaderResource;
        }
        else
        {
            commands.ResourceBarrier([
                RHIResourceBarrier.Transition(_next, _nextState, RHIResourceState.UnorderedAccess)
            ]);
        }

        _nextState = RHIResourceState.UnorderedAccess;
        _writing = true;
    }

    /// <summary>Transition <see cref="Next"/> back to <see cref="RHIResourceState.ShaderResource"/> and swap <see cref="Current"/> and <see cref="Next"/>.</summary>
    public void EndWrite(IRHICommandList commands)
    {
        ObjectDisposedException.ThrowIf(!_current.IsValid, this);
        ArgumentNullException.ThrowIfNull(commands);
        if (!_writing)
        {
            throw new InvalidOperationException("EndWrite requires a preceding BeginWrite.");
        }

        commands.ResourceBarrier([
            RHIResourceBarrier.Transition(_next, RHIResourceState.UnorderedAccess, RHIResourceState.ShaderResource)
        ]);
        _nextState = RHIResourceState.ShaderResource;
        (_current, _next) = (_next, _current);
        (_currentState, _nextState) = (_nextState, _currentState);
        _writing = false;
    }

    /// <summary>Record one or more ping-pong compute steps using a generated <see cref="AibouGridAttribute"/> pipeline.</summary>
    public void Dispatch(IRHICommandList commands, RHIPipelineHandle pipeline, VFXGridFrame frame, int steps = 1)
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
            VFXGridFrame stepFrame = frame;
            stepFrame.Width = (uint)Width;
            stepFrame.Height = (uint)Height;
            stepFrame.Depth = (uint)Depth;
            stepFrame.Time = frame.Time + i * frame.DeltaTime;

            BeginWrite(commands);
            commands.SetPipeline(pipeline);
            commands.SetShaderConstants(0, 0, MemoryMarshal.Cast<VFXGridFrame, uint>(MemoryMarshal.CreateReadOnlySpan(ref stepFrame, 1)));
            commands.SetShaderBuffer(0, 1, RHIBindingKind.ReadOnlyStorageBuffer, _current);
            commands.SetShaderBuffer(0, 2, RHIBindingKind.ReadWriteStorageBuffer, _next);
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

    private static void UploadZeroes(IRHIDevice device, RHIBufferHandle buffer, int cellCount)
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
