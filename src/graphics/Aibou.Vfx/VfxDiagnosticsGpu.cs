using System.Runtime.InteropServices;
using Aibou.Rhi;
using Aibou.Vfx.Shaders;

namespace Aibou.Vfx;

/// <summary>Draws GPU-resident vector-grid, particle occupancy and event-budget diagnostics.</summary>
/// <remarks>
/// The caller owns both pipelines, render targets and input buffers. The caller must transition all input
/// buffers to <see cref="RhiResourceState.ShaderResource"/> and set a viewport and scissor matching the view.
/// </remarks>
public static class VfxDiagnosticsGpu
{
    /// <summary>Draw the selected grid slice, then overlay live particles and event/spawn budget bars.</summary>
    public static void Draw(
        IRhiCommandList commands,
        RhiPipelineHandle backgroundPipeline,
        RhiPipelineHandle particlesPipeline,
        RhiBufferHandle grid,
        RhiBufferHandle particles,
        RhiBufferHandle eventCounters,
        in VfxDiagnosticsGpuView view)
    {
        ArgumentNullException.ThrowIfNull(commands);
        if (!backgroundPipeline.IsValid)
        {
            throw new ArgumentException("A valid background pipeline is required.", nameof(backgroundPipeline));
        }
        if (!particlesPipeline.IsValid)
        {
            throw new ArgumentException("A valid particle pipeline is required.", nameof(particlesPipeline));
        }
        if (!grid.IsValid)
        {
            throw new ArgumentException("A valid grid buffer is required.", nameof(grid));
        }
        if (!particles.IsValid)
        {
            throw new ArgumentException("A valid particle buffer is required.", nameof(particles));
        }
        if (!eventCounters.IsValid)
        {
            throw new ArgumentException("A valid event-counter buffer is required.", nameof(eventCounters));
        }
        if (view.OutputWidth == 0 || view.OutputHeight == 0 ||
            view.GridWidth == 0 || view.GridHeight == 0 || view.GridDepth == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(view), "Output and grid dimensions must be non-zero.");
        }
        if (view.Slice >= view.GridDepth)
        {
            throw new ArgumentOutOfRangeException(nameof(view), "The selected slice must be inside the grid.");
        }
        if (view.EventCapacity == 0 || view.SpawnCapacity == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(view), "Event and spawn capacities must be non-zero.");
        }
        if (!float.IsFinite(view.GridOrigin.X) || !float.IsFinite(view.GridOrigin.Y) ||
            !float.IsFinite(view.GridOrigin.Z) || !float.IsFinite(view.GridSpacing) ||
            view.GridSpacing <= 0f || !float.IsFinite(view.ValueRange) || view.ValueRange <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(view), "Grid mapping and value range must be finite and positive.");
        }

        var constants = new VfxDiagnosticsGpuShader.Constants
        {
            OutputWidth = view.OutputWidth,
            OutputHeight = view.OutputHeight,
            GridWidth = view.GridWidth,
            GridHeight = view.GridHeight,
            GridDepth = view.GridDepth,
            Slice = view.Slice,
            ParticleCount = view.ParticleCount,
            EventCapacity = view.EventCapacity,
            SpawnCapacity = view.SpawnCapacity,
            ValueRange = view.ValueRange,
            GridOriginSpacing = new Aibou.Shaders.Float4(
                view.GridOrigin.X, view.GridOrigin.Y, view.GridOrigin.Z, view.GridSpacing)
        };
        ReadOnlySpan<uint> packed = MemoryMarshal.Cast<VfxDiagnosticsGpuShader.Constants, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1));

        commands.SetPipeline(backgroundPipeline);
        commands.SetShaderConstants(0, 0, packed);
        commands.SetShaderBuffer(0, 1, RhiBindingKind.ReadOnlyStorageBuffer, grid);
        commands.SetShaderBuffer(0, 2, RhiBindingKind.ReadOnlyStorageBuffer, eventCounters);
        commands.DrawInstanced(3);

        if (view.ParticleCount == 0)
        {
            return;
        }

        commands.SetPipeline(particlesPipeline);
        commands.SetShaderConstants(0, 0, packed);
        commands.SetShaderBuffer(0, 1, RhiBindingKind.ReadOnlyStorageBuffer, particles);
        commands.DrawInstanced(3, view.ParticleCount);
    }
}
