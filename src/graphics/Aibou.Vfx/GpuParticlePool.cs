using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rhi;
using Aibou.Shaders;
using Aibou.Vfx.Shaders;

namespace Aibou.Vfx;

/// <summary>Persistent particle slots. Record on one graphics queue; pipelines and frame lifetime belong to the caller.</summary>
public sealed class GpuParticlePool : IDisposable
{
    private readonly IRhiDevice _device;
    private readonly VfxMemoryBudget? _memoryBudget;
    private readonly VfxMemoryBudgetReservation? _memoryReservation;
    private readonly VfxMemoryEstimate _memoryEstimate;
    private readonly RhiResourceBarrier[] _barrier = new RhiResourceBarrier[1];
    private RhiResourceState _state = RhiResourceState.Common;
    private RhiBufferHandle _buffer;

    /// <summary>Initialize all slots, including any reserved inactive particles, before frame recording.</summary>
    public GpuParticlePool(IRhiDevice device, ReadOnlySpan<VfxParticle> initial)
        : this(device, initial, null)
    {
    }

    /// <summary>Initialize all slots with optional VFX allocation and per-frame bandwidth admission.</summary>
    public GpuParticlePool(IRhiDevice device, ReadOnlySpan<VfxParticle> initial, VfxMemoryBudget? memoryBudget)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (initial.IsEmpty)
        {
            throw new ArgumentException("Provide at least one particle slot.", nameof(initial));
        }
        _device = device;
        _memoryBudget = memoryBudget;
        Count = (uint)initial.Length;
        _memoryEstimate = VfxMemoryEstimate.ForParticles(Count);
        VfxMemoryBudgetReservation? reservation = memoryBudget?.Reserve(_memoryEstimate);
        try
        {
            const RhiBufferUsage usage = RhiBufferUsage.ShaderResource | RhiBufferUsage.UnorderedAccess
                | RhiBufferUsage.CopySrc | RhiBufferUsage.CopyDst;
            _buffer = device.CreateBuffer(new RhiBufferDesc(_memoryEstimate.ResidentBytes, usage,
                VfxMemoryEstimate.SelectBufferHeapType(device.Capabilities, usage), 64));
            device.UploadBufferData(_buffer, initial);
            _memoryReservation = reservation;
        }
        catch
        {
            if (_buffer.IsValid)
            {
                device.DestroyBuffer(_buffer);
            }
            reservation?.Dispose();
            throw;
        }
    }

    /// <summary>Number of allocated slots.</summary>
    public uint Count { get; }

    /// <summary>Particle SRV after dispatch, for custom mesh and trail renderers.</summary>
    public RhiBufferHandle Buffer => _buffer;

    /// <summary>Starts building a GPU-resident particle event router with this pool as the initial source.</summary>
    public GpuParticleEventRouterBuilder CreateEventRouter()
    {
        ObjectDisposedException.ThrowIf(!_buffer.IsValid, this);
        return new GpuParticleEventRouterBuilder(this);
    }

    internal void Transition(IRhiCommandList commands, RhiResourceState target)
    {
        ObjectDisposedException.ThrowIf(!_buffer.IsValid, this);
        if (_state == target && target != RhiResourceState.UnorderedAccess)
        {
            return;
        }
        _barrier[0] = RhiResourceBarrier.Transition(_buffer, _state, target);
        commands.ResourceBarrier(_barrier);
        _state = target;
    }

    /// <summary>Run a generated compute pipeline over all slots. May be chained for ordered simulation stages.</summary>
    public void Dispatch(IRhiCommandList commands, RhiPipelineHandle pipeline, VfxFrame frame)
        => Dispatch(commands, pipeline, frame, null);

    /// <summary>Run a compute pipeline over all slots, binding additional data interfaces before dispatch.</summary>
    public void Dispatch(IRhiCommandList commands, RhiPipelineHandle pipeline, VfxFrame frame,
        Action<IRhiCommandList>? bindResources)
    {
        ObjectDisposedException.ThrowIf(!_buffer.IsValid, this);
        _memoryBudget?.RecordDispatch(_memoryEstimate, _device.CurrentFrameIndex);
        frame.Count = Count;
        commands.ResourceBarrier([RhiResourceBarrier.Transition(_buffer, _state, RhiResourceState.UnorderedAccess)]);
        commands.SetPipeline(pipeline);
        commands.SetShaderConstants(0, 0, MemoryMarshal.Cast<VfxFrame, uint>(MemoryMarshal.CreateReadOnlySpan(ref frame, 1)));
        commands.SetShaderBuffer(0, 1, RhiBindingKind.ReadWriteStorageBuffer, _buffer);
        bindResources?.Invoke(commands);
        commands.Dispatch((Count + 63u) / 64u, 1, 1);
        commands.ResourceBarrier([RhiResourceBarrier.Transition(_buffer, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource)]);
        _state = RhiResourceState.ShaderResource;
    }

    /// <summary>Bind the resident particle state as a read-only data interface after a dispatch.</summary>
    public void BindReadOnly(IRhiCommandList commands, uint group, uint slot)
    {
        ObjectDisposedException.ThrowIf(!_buffer.IsValid, this);
        ArgumentNullException.ThrowIfNull(commands);
        if (_state != RhiResourceState.ShaderResource)
        {
            throw new InvalidOperationException("Dispatch before reading particles as a data interface.");
        }
        commands.SetShaderBuffer(group, slot, RhiBindingKind.ReadOnlyStorageBuffer, _buffer);
    }

    /// <summary>Draw rotated sprites after dispatch with the caller's targets and viewport. Size is pixel diameter.</summary>
    public void DrawSprites(IRhiCommandList commands, RhiPipelineHandle pipeline, in Matrix4x4 viewProjection,
        uint width, uint height, float aspect = 1f)
    {
        ObjectDisposedException.ThrowIf(!_buffer.IsValid, this);
        ArgumentOutOfRangeException.ThrowIfZero(width);
        ArgumentOutOfRangeException.ThrowIfZero(height);
        if (_state != RhiResourceState.ShaderResource)
        {
            throw new InvalidOperationException("Dispatch before drawing sprites.");
        }
        ref readonly Matrix4x4 m = ref viewProjection;
        var view = new VfxSpriteShader.Camera
        {
            X = new Float4(m.M11, m.M21, m.M31, m.M41),
            Y = new Float4(m.M12, m.M22, m.M32, m.M42),
            Z = new Float4(m.M13, m.M23, m.M33, m.M43),
            W = new Float4(m.M14, m.M24, m.M34, m.M44),
            Scale = new Float4(1f / width, 1f / height, aspect, 0f)
        };
        commands.SetPipeline(pipeline);
        VfxSpriteShader.Bindings.SetView(commands, in view);
        VfxSpriteShader.Bindings.SetPoints(commands, _buffer);
        commands.DrawInstanced(3, Count);
    }

    /// <summary>Release after all recorded work using the pool has completed.</summary>
    public void Dispose()
    {
        if (_buffer.IsValid)
        {
            RhiBufferHandle buffer = _buffer;
            _buffer = default;
            try
            {
                _device.DestroyBuffer(buffer);
            }
            finally
            {
                _memoryReservation?.Dispose();
            }
        }
    }
}
