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
    private RhiTextureHandle _whiteTexture;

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
            _whiteTexture = device.CreateTexture(new RhiTextureDesc(1, 1, RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst, DebugName: "VfxSpriteWhite"));
            device.UploadTexture2D(_whiteTexture, [255, 255, 255, 255], 1, 1);
            _memoryReservation = reservation;
        }
        catch
        {
            if (_whiteTexture.IsValid)
            {
                device.DestroyTexture(_whiteTexture);
                _whiteTexture = default;
            }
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

    internal RhiTextureHandle WhiteTexture => _whiteTexture;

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

    internal void DispatchDepthCollision(IRhiCommandList commands, RhiPipelineHandle pipeline,
        in VfxDepthCollisionFrame frame, RhiTextureHandle normalDepth)
    {
        ObjectDisposedException.ThrowIf(!_buffer.IsValid, this);
        if (!pipeline.IsValid || !normalDepth.IsValid || frame.DimensionsCount.z == 0)
        {
            return;
        }
        if (_state != RhiResourceState.ShaderResource)
        {
            throw new InvalidOperationException("Dispatch particle simulation before depth collision.");
        }
        _memoryBudget?.RecordDispatch(_memoryEstimate, _device.CurrentFrameIndex);
        commands.ResourceBarrier([RhiResourceBarrier.Transition(_buffer, _state, RhiResourceState.UnorderedAccess)]);
        commands.SetPipeline(pipeline);
        VfxDepthCollisionFrame frameCopy = frame;
        commands.SetShaderConstants(0, 0,
            MemoryMarshal.Cast<VfxDepthCollisionFrame, uint>(MemoryMarshal.CreateReadOnlySpan(ref frameCopy, 1)));
        commands.SetShaderBuffer(0, 1, RhiBindingKind.ReadWriteStorageBuffer, _buffer);
        commands.SetShaderTexture(1, 0, normalDepth);
        commands.Dispatch((frame.DimensionsCount.z + 63u) / 64u, 1, 1);
        commands.ResourceBarrier([RhiResourceBarrier.Transition(_buffer, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource)]);
        _state = RhiResourceState.ShaderResource;
    }

    /// <summary>Run a generated compute pipeline over all slots. May be chained for ordered simulation stages.</summary>
    public void Dispatch(IRhiCommandList commands, RhiPipelineHandle pipeline, VfxFrame frame)
        => Dispatch(commands, pipeline, frame, null);

    /// <summary>Run a compute pipeline over all slots, binding additional data interfaces before dispatch.</summary>
    public void Dispatch(IRhiCommandList commands, RhiPipelineHandle pipeline, VfxFrame frame,
        Action<IRhiCommandList>? bindResources)
        => Dispatch(commands, pipeline, frame, Count, bindResources);

    /// <summary>Run a compute pipeline over a bounded prefix of slots, binding optional data interfaces.</summary>
    public void Dispatch(IRhiCommandList commands, RhiPipelineHandle pipeline, VfxFrame frame, uint activeCount,
        Action<IRhiCommandList>? bindResources = null)
    {
        ObjectDisposedException.ThrowIf(!_buffer.IsValid, this);
        activeCount = Math.Min(activeCount, Count);
        if (activeCount == 0)
        {
            return;
        }
        _memoryBudget?.RecordDispatch(_memoryEstimate, _device.CurrentFrameIndex);
        frame.Count = activeCount;
        commands.ResourceBarrier([RhiResourceBarrier.Transition(_buffer, _state, RhiResourceState.UnorderedAccess)]);
        commands.SetPipeline(pipeline);
        commands.SetShaderConstants(0, 0, MemoryMarshal.Cast<VfxFrame, uint>(MemoryMarshal.CreateReadOnlySpan(ref frame, 1)));
        commands.SetShaderBuffer(0, 1, RhiBindingKind.ReadWriteStorageBuffer, _buffer);
        bindResources?.Invoke(commands);
        commands.Dispatch((activeCount + 63u) / 64u, 1, 1);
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
        uint width, uint height, float aspect = 1f, uint activeCount = uint.MaxValue,
        VfxSceneLighting? sceneLighting = null, RhiTextureHandle texture = default)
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
            Scale = new Float4(1f / width, 1f / height, aspect, 0f),
            TextureEnabled = texture.IsValid ? 1u : 0u
        };
        commands.SetPipeline(pipeline);
        VfxSpriteShader.Bindings.SetView(commands, in view);
        VfxSpriteShader.Bindings.SetPoints(commands, _buffer);
        commands.SetShaderTexture(0, 3, texture.IsValid ? texture : _whiteTexture);
        commands.SetShaderSampler(0, 4, RhiBindingSamplerType.Filtering);
        VfxSceneLighting scene = sceneLighting ?? new VfxSceneLighting { Ambient = Vector3.One };
        var lights = new VfxSpriteShader.Lighting
        {
            SunDirection = Pack(scene.SunDirection),
            SunColor = Pack(scene.SunColor),
            Ambient = Pack(scene.Ambient),
            PointPositionRange0 = PackPosition(scene.Point0),
            PointColor0 = PackColor(scene.Point0),
            PointPositionRange1 = PackPosition(scene.Point1),
            PointColor1 = PackColor(scene.Point1),
            PointPositionRange2 = PackPosition(scene.Point2),
            PointColor2 = PackColor(scene.Point2),
            PointPositionRange3 = PackPosition(scene.Point3),
            PointColor3 = PackColor(scene.Point3)
        };
        VfxSpriteShader.Bindings.SetLights(commands, in lights);
        commands.DrawInstanced(3, Math.Min(activeCount, Count));
    }

    private static Float4 Pack(Vector3 value) => new(new Float3(value.X, value.Y, value.Z), 0f);

    private static Float4 PackPosition(VfxPointLightData light) =>
        new(new Float3(light.Position.X, light.Position.Y, light.Position.Z), light.Range);

    private static Float4 PackColor(VfxPointLightData light) =>
        new(new Float3(light.Color.X, light.Color.Y, light.Color.Z), 1f);

    /// <summary>Release after all recorded work using the pool has completed.</summary>
    public void Dispose()
    {
        try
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
        finally
        {
            if (_whiteTexture.IsValid)
            {
                _device.DestroyTexture(_whiteTexture);
                _whiteTexture = default;
            }
        }
    }
}
