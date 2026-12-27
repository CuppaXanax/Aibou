using System.Numerics;
using Aibou.RHI;
using Aibou.Shaders;
using Aibou.VFX.Shaders;

namespace Aibou.VFX;

/// <summary>
/// GPU-resident visual fluid simulation built on double-buffered <see cref="GpuVFXGrid"/> storage.
/// Supports buoyant smoke, swirling ink, combusting fire, and 2D surface ripples with zero per-step
/// managed allocations and no gameplay physics coupling.
/// </summary>
public sealed class GpuVFXFluid : IDisposable
{
    private const int MaxTransientImpulses = 32;

    private readonly VFXFluidEmitter[] _impulses = new VFXFluidEmitter[MaxTransientImpulses];
    private readonly IRHIDevice _device;
    private int _impulseCount;
    private RHITextureHandle _emptyNormalDepth;
    private bool _disposed;

    /// <summary>
    /// Allocates GPU grids for <paramref name="descriptor"/> and uploads optional initial field and
    /// velocity states (defaulting to zero-filled grids).
    /// </summary>
    public GpuVFXFluid(
        IRHIDevice device,
        VFXFluidDescriptor descriptor,
        ReadOnlySpan<Float4> initialField = default,
        ReadOnlySpan<Float4> initialVelocity = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(descriptor);

        int cellCount = descriptor.CellCount;
        if (!initialField.IsEmpty && initialField.Length != cellCount)
        {
            throw new ArgumentException($"Expected {cellCount} Float4 cells for initialField.", nameof(initialField));
        }
        if (!initialVelocity.IsEmpty && initialVelocity.Length != cellCount)
        {
            throw new ArgumentException($"Expected {cellCount} Float4 cells for initialVelocity.", nameof(initialVelocity));
        }

        Descriptor = descriptor;
        _device = device;
        Float4[]? zeros = null;
        ReadOnlySpan<Float4> fieldSpan;
        if (initialField.IsEmpty)
        {
            zeros = new Float4[cellCount];
            fieldSpan = zeros;
        }
        else
        {
            fieldSpan = initialField;
        }

        Field = new GpuVFXGrid(device, descriptor.Width, descriptor.Height, descriptor.Depth, fieldSpan);
        if (descriptor.Kind != VFXFluidKind.Ripples)
        {
            try
            {
                zeros ??= new Float4[cellCount];
                ReadOnlySpan<Float4> velocitySpan = initialVelocity.IsEmpty ? zeros : initialVelocity;
                Velocity = new GpuVFXGrid(device, descriptor.Width, descriptor.Height, descriptor.Depth, velocitySpan);
                Pressure = new GpuVFXGrid(device, descriptor.Width, descriptor.Height, descriptor.Depth, zeros);
            }
            catch
            {
                Pressure?.Dispose();
                Velocity?.Dispose();
                Field.Dispose();
                throw;
            }
        }
    }

    /// <summary>Immutable descriptor defining this fluid simulation.</summary>
    public VFXFluidDescriptor Descriptor { get; }

    /// <summary>Visual fluid kind.</summary>
    public VFXFluidKind Kind => Descriptor.Kind;

    /// <summary>Grid width in cells (X, fastest axis).</summary>
    public int Width => Descriptor.Width;

    /// <summary>Grid height in cells (Y).</summary>
    public int Height => Descriptor.Height;

    /// <summary>Grid depth in cells (Z).</summary>
    public int Depth => Descriptor.Depth;

    /// <summary>Primary double-buffered visual field grid (smoke/ink/fire channels or ripple height/slope).</summary>
    public GpuVFXGrid Field { get; }

    /// <summary>Double-buffered velocity grid for Smoke, Ink, and Fire; <see langword="null"/> for Ripples.</summary>
    public GpuVFXGrid? Velocity { get; }

    /// <summary>Double-buffered pressure/divergence grid for Smoke, Ink, and Fire; <see langword="null"/> for Ripples.</summary>
    public GpuVFXGrid? Pressure { get; }

    /// <summary>Total number of recorded simulation steps.</summary>
    public long StepCount { get; private set; }

    /// <summary>Number of queued one-shot impulses pending the next <see cref="Step"/>.</summary>
    public int PendingImpulseCount => _impulseCount;

    /// <summary>
    /// Queues a one-shot emitter/impulse to be injected on the next <see cref="Step"/>.
    /// Does not allocate. Throws <see cref="InvalidOperationException"/> if the queue is full (32 impulses).
    /// </summary>
    public void AddImpulse(VFXFluidEmitter impulse)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        VFXFluidBuilder.ValidateEmitter(impulse);
        if (_impulseCount >= MaxTransientImpulses)
        {
            throw new InvalidOperationException($"Cannot queue more than {MaxTransientImpulses} impulses per step.");
        }
        _impulses[_impulseCount++] = impulse;
    }

    /// <summary>Discards any queued one-shot impulses without stepping.</summary>
    public void ClearImpulses()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _impulseCount = 0;
    }

    /// <summary>
    /// Records one simulation step onto <paramref name="commands"/> using supplied
    /// <paramref name="pipelines"/> and clears queued transient impulses.
    /// </summary>
    public void Step(IRHICommandList commands, in VFXFluidPipelines pipelines, float? deltaTime = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ObjectDisposedException.ThrowIf(_disposed, this);

        float dt = deltaTime ?? Descriptor.FixedDeltaTime;
        if (!float.IsFinite(dt) || dt <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaTime), "Delta time must be finite and positive.");
        }

        pipelines.ValidateFor(Descriptor.Kind, Descriptor.PressureIterations);

        uint gx = ((uint)Width + 7u) / 8u;
        uint gy = ((uint)Height + 7u) / 8u;
        uint gz = (uint)Depth;

        if (Descriptor.Kind == VFXFluidKind.Ripples)
        {
            StepRipples(commands, in pipelines, dt, gx, gy, gz);
        }
        else
        {
            StepIncompressible(commands, in pipelines, dt, gx, gy, gz);
        }

        _impulseCount = 0;
        StepCount++;
    }

    /// <summary>
    /// Draws a 2D XY slice of <see cref="Field"/> (<see cref="GpuVFXGrid.Current"/>) to the caller's
    /// active render target using a graphics pipeline compiled from <see cref="VFXFluidShaders.Display"/>.
    /// </summary>
    public void Draw(
        IRHICommandList commands,
        RHIPipelineHandle displayPipeline,
        int sliceZ = 0,
        Float4? background = null,
        Float4? tint = null,
        float exposure = 1f,
        float gain = 1f)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!displayPipeline.IsValid)
        {
            throw new ArgumentException("Display pipeline handle must be valid.", nameof(displayPipeline));
        }
        if ((uint)sliceZ >= (uint)Depth)
        {
            throw new ArgumentOutOfRangeException(nameof(sliceZ));
        }
        if (!float.IsFinite(exposure) || exposure <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(exposure));
        }
        if (!float.IsFinite(gain) || gain <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(gain));
        }

        Float4 bg = background ?? DefaultBackground(Descriptor.Kind);
        Float4 tc = tint ?? DefaultTint(Descriptor.Kind);
        var constants = new VFXFluidDisplayShader.DisplayConstants
        {
            GridAndSlice = new UInt4((uint)Width, (uint)Height, (uint)Depth, (uint)sliceZ),
            ModeAndPad = new UInt4((uint)Descriptor.Kind, 0u, 0u, 0u),
            BackgroundAndExposure = new Float4(bg.x, bg.y, bg.z, exposure),
            TintAndGain = new Float4(tc.x, tc.y, tc.z, gain)
        };

        commands.SetPipeline(displayPipeline);
        VFXFluidDisplayShader.Bindings.SetConstants(commands, in constants);
        VFXFluidDisplayShader.Bindings.SetField(commands, Field.Current);
        commands.DrawInstanced(3, 1);
    }

    /// <summary>Raymarches a 3D fluid field through the supplied world-space bounding box.</summary>
    public void DrawVolume(IRHICommandList commands, RHIPipelineHandle volumePipeline,
        Vector3 boundsMin, Vector3 boundsMax, in Matrix4x4 viewProjection, Vector3 cameraPosition,
        Vector3 cameraForward, VFXSceneLighting lighting, uint targetWidth, uint targetHeight,
        RHITextureHandle normalDepth = default, int stepCount = 64, float extinction = 1f,
        float densityScale = 1f, float shadowDistance = 0.15f)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Depth <= 1)
        {
            throw new InvalidOperationException("DrawVolume requires a 3D fluid with Depth greater than one.");
        }
        VFXFluidVolumeRenderer.ValidateBoundsAndSteps(boundsMin, boundsMax, stepCount);
        if (!normalDepth.IsValid)
        {
            if (!_emptyNormalDepth.IsValid)
            {
                _emptyNormalDepth = _device.CreateTexture(new RHITextureDesc(1, 1, RHIFormat.R8G8B8A8_UNorm,
                    RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst, DebugName: "VFXEmptyNormalDepth"));
                _device.UploadTexture2D(_emptyNormalDepth, [0, 0, 0, 0], 1, 1);
            }
            normalDepth = _emptyNormalDepth;
        }
        VFXFluidVolumeRenderer.DrawCore(commands, this, volumePipeline, boundsMin, boundsMax,
            viewProjection, cameraPosition, cameraForward, lighting, targetWidth, targetHeight, normalDepth,
            stepCount, extinction, densityScale, shadowDistance);
    }

    /// <summary>Releases all owned <see cref="GpuVFXGrid"/> buffers after GPU work has completed.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        if (_emptyNormalDepth.IsValid)
        {
            _device.DestroyTexture(_emptyNormalDepth);
            _emptyNormalDepth = default;
        }
        Pressure?.Dispose();
        Velocity?.Dispose();
        Field.Dispose();
    }

    private void StepRipples(
        IRHICommandList commands,
        in VFXFluidPipelines pipelines,
        float dt,
        uint gx,
        uint gy,
        uint gz)
    {
        ReadOnlySpan<VFXFluidEmitter> staticEmitters = Descriptor.Emitters;
        for (int i = 0; i < staticEmitters.Length; i++)
        {
            DispatchSplat(commands, pipelines.Splat, Field, staticEmitters[i], dt, isVelocity: false, rippleMode: true, gx, gy, gz);
        }
        for (int i = 0; i < _impulseCount; i++)
        {
            DispatchSplat(commands, pipelines.Splat, Field, _impulses[i], 1f, isVelocity: false, rippleMode: true, gx, gy, gz);
        }

        var constants = new VFXFluidRippleStepShader.RippleConstants
        {
            GridAndBoundary = new UInt4((uint)Width, (uint)Height, (uint)Depth, (uint)Descriptor.Boundary),
            WaveParams = new Float4(dt, Descriptor.WaveSpeed, Descriptor.WaveDamping, 0f)
        };

        Field.BeginWrite(commands);
        commands.SetPipeline(pipelines.RippleStep);
        VFXFluidRippleStepShader.Bindings.SetConstants(commands, in constants);
        VFXFluidRippleStepShader.Bindings.SetFieldIn(commands, Field.Current);
        VFXFluidRippleStepShader.Bindings.SetFieldOut(commands, Field.Next);
        commands.Dispatch(gx, gy, gz);
        Field.EndWrite(commands);
    }

    private void StepIncompressible(
        IRHICommandList commands,
        in VFXFluidPipelines pipelines,
        float dt,
        uint gx,
        uint gy,
        uint gz)
    {
        GpuVFXGrid velocity = Velocity!;
        GpuVFXGrid pressure = Pressure!;

        // 1. Inject authored continuous emitters and one-shot impulses.
        ReadOnlySpan<VFXFluidEmitter> staticEmitters = Descriptor.Emitters;
        for (int i = 0; i < staticEmitters.Length; i++)
        {
            ref readonly VFXFluidEmitter e = ref staticEmitters[i];
            if (e.Velocity.LengthSquared() > 0f)
            {
                DispatchSplat(commands, pipelines.Splat, velocity, e, dt, isVelocity: true, rippleMode: false, gx, gy, gz);
            }
            if (e.Value.LengthSquared() > 0f)
            {
                DispatchSplat(commands, pipelines.Splat, Field, e, dt, isVelocity: false, rippleMode: false, gx, gy, gz);
            }
        }
        for (int i = 0; i < _impulseCount; i++)
        {
            ref readonly VFXFluidEmitter e = ref _impulses[i];
            if (e.Velocity.LengthSquared() > 0f)
            {
                DispatchSplat(commands, pipelines.Splat, velocity, e, 1f, isVelocity: true, rippleMode: false, gx, gy, gz);
            }
            if (e.Value.LengthSquared() > 0f)
            {
                DispatchSplat(commands, pipelines.Splat, Field, e, 1f, isVelocity: false, rippleMode: false, gx, gy, gz);
            }
        }

        // 2. Semi-Lagrangian velocity advection + buoyancy + vorticity confinement + wind.
        var advectVelConstants = new VFXFluidAdvectVelocityShader.AdvectVelocityConstants
        {
            GridAndBoundary = new UInt4((uint)Width, (uint)Height, (uint)Depth, (uint)Descriptor.Boundary),
            SimParams = new Float4(dt, Descriptor.VelocityDissipation, Descriptor.Buoyancy, Descriptor.Gravity),
            VorticityAndKind = new Float4(Descriptor.Vorticity, (float)(int)Descriptor.Kind, 0f, 0f),
            Wind = new Float4(Descriptor.Wind.X, Descriptor.Wind.Y, Descriptor.Wind.Z, 0f)
        };
        velocity.BeginWrite(commands);
        commands.SetPipeline(pipelines.AdvectVelocity);
        VFXFluidAdvectVelocityShader.Bindings.SetConstants(commands, in advectVelConstants);
        VFXFluidAdvectVelocityShader.Bindings.SetVelocityIn(commands, velocity.Current);
        VFXFluidAdvectVelocityShader.Bindings.SetFieldIn(commands, Field.Current);
        VFXFluidAdvectVelocityShader.Bindings.SetVelocityOut(commands, velocity.Next);
        commands.Dispatch(gx, gy, gz);
        velocity.EndWrite(commands);

        // 3. Divergence + Jacobi pressure projection.
        if (Descriptor.PressureIterations > 0)
        {
            var divConstants = new VFXFluidDivergenceShader.DivergenceConstants
            {
                GridAndBoundary = new UInt4((uint)Width, (uint)Height, (uint)Depth, (uint)Descriptor.Boundary),
                Params = new Float4(0.8f, 0f, 0f, 0f)
            };
            pressure.BeginWrite(commands);
            commands.SetPipeline(pipelines.Divergence);
            VFXFluidDivergenceShader.Bindings.SetConstants(commands, in divConstants);
            VFXFluidDivergenceShader.Bindings.SetVelocityIn(commands, velocity.Current);
            VFXFluidDivergenceShader.Bindings.SetPressureIn(commands, pressure.Current);
            VFXFluidDivergenceShader.Bindings.SetPressureOut(commands, pressure.Next);
            commands.Dispatch(gx, gy, gz);
            pressure.EndWrite(commands);

            var jacobiConstants = new VFXFluidPressureJacobiShader.PressureConstants
            {
                GridAndBoundary = new UInt4((uint)Width, (uint)Height, (uint)Depth, (uint)Descriptor.Boundary)
            };
            for (int iter = 0; iter < Descriptor.PressureIterations; iter++)
            {
                pressure.BeginWrite(commands);
                commands.SetPipeline(pipelines.PressureJacobi);
                VFXFluidPressureJacobiShader.Bindings.SetConstants(commands, in jacobiConstants);
                VFXFluidPressureJacobiShader.Bindings.SetPressureIn(commands, pressure.Current);
                VFXFluidPressureJacobiShader.Bindings.SetPressureOut(commands, pressure.Next);
                commands.Dispatch(gx, gy, gz);
                pressure.EndWrite(commands);
            }

            var projectConstants = new VFXFluidProjectShader.ProjectConstants
            {
                GridAndBoundary = new UInt4((uint)Width, (uint)Height, (uint)Depth, (uint)Descriptor.Boundary)
            };
            velocity.BeginWrite(commands);
            commands.SetPipeline(pipelines.Project);
            VFXFluidProjectShader.Bindings.SetConstants(commands, in projectConstants);
            VFXFluidProjectShader.Bindings.SetVelocityIn(commands, velocity.Current);
            VFXFluidProjectShader.Bindings.SetPressureIn(commands, pressure.Current);
            VFXFluidProjectShader.Bindings.SetVelocityOut(commands, velocity.Next);
            commands.Dispatch(gx, gy, gz);
            velocity.EndWrite(commands);
        }

        // 4. Advect visual field (smoke/ink/fire) through divergence-free velocity.
        var advectFieldConstants = new VFXFluidAdvectFieldShader.AdvectFieldConstants
        {
            GridAndKind = new UInt4((uint)Width, (uint)Height, (uint)Depth, (uint)Descriptor.Kind),
            DissipationAndBoundary = new Float4(
                dt,
                Descriptor.FieldDissipation,
                Descriptor.TemperatureDissipation,
                (float)(int)Descriptor.Boundary),
            CombustionParams = new Float4(
                Descriptor.FuelBurnRate,
                Descriptor.IgnitionTemperature,
                Descriptor.SmokeYield,
                Descriptor.CoolingRate)
        };
        Field.BeginWrite(commands);
        commands.SetPipeline(pipelines.AdvectField);
        VFXFluidAdvectFieldShader.Bindings.SetConstants(commands, in advectFieldConstants);
        VFXFluidAdvectFieldShader.Bindings.SetVelocityIn(commands, velocity.Current);
        VFXFluidAdvectFieldShader.Bindings.SetFieldIn(commands, Field.Current);
        VFXFluidAdvectFieldShader.Bindings.SetFieldOut(commands, Field.Next);
        commands.Dispatch(gx, gy, gz);
        Field.EndWrite(commands);
    }

    private void DispatchSplat(
        IRHICommandList commands,
        RHIPipelineHandle splatPipeline,
        GpuVFXGrid target,
        in VFXFluidEmitter emitter,
        float scale,
        bool isVelocity,
        bool rippleMode,
        uint gx,
        uint gy,
        uint gz)
    {
        uint mode = rippleMode ? 1u : (isVelocity ? 0u : 2u);
        Float4 value = isVelocity
            ? new Float4(emitter.Velocity.X, emitter.Velocity.Y, emitter.Velocity.Z, 0f)
            : new Float4(emitter.Value.X, emitter.Value.Y, emitter.Value.Z, emitter.Value.W);

        var constants = new VFXFluidSplatShader.SplatConstants
        {
            GridAndMode = new UInt4((uint)Width, (uint)Height, (uint)Depth, mode),
            CenterAndRadius = new Float4(emitter.Position.X, emitter.Position.Y, emitter.Position.Z, emitter.Radius),
            Value = value,
            Params = new Float4(emitter.Strength * scale, 4f, 0f, 0f)
        };

        target.BeginWrite(commands);
        commands.SetPipeline(splatPipeline);
        VFXFluidSplatShader.Bindings.SetConstants(commands, in constants);
        VFXFluidSplatShader.Bindings.SetSource(commands, target.Current);
        VFXFluidSplatShader.Bindings.SetDestination(commands, target.Next);
        commands.Dispatch(gx, gy, gz);
        target.EndWrite(commands);
    }

    private static Float4 DefaultBackground(VFXFluidKind kind) => kind switch
    {
        VFXFluidKind.Smoke => new Float4(0.06f, 0.07f, 0.09f, 1f),
        VFXFluidKind.Ink => new Float4(0.04f, 0.05f, 0.08f, 1f),
        VFXFluidKind.Fire => new Float4(0.02f, 0.02f, 0.03f, 1f),
        VFXFluidKind.Ripples => new Float4(0.03f, 0.10f, 0.18f, 1f),
        _ => new Float4(0f, 0f, 0f, 1f)
    };

    private static Float4 DefaultTint(VFXFluidKind kind) => kind switch
    {
        VFXFluidKind.Ripples => new Float4(0.18f, 0.62f, 0.82f, 1f),
        _ => new Float4(1f, 1f, 1f, 1f)
    };
}
