using System.Numerics;

namespace Aibou.Vfx;

/// <summary>Describes the output and source-space mapping for a GPU VFX diagnostics view.</summary>
public readonly struct VfxDiagnosticsGpuView
{
    /// <summary>Configure output size, grid slice and resource-space mapping.</summary>
    public VfxDiagnosticsGpuView(
        uint outputWidth,
        uint outputHeight,
        uint gridWidth,
        uint gridHeight,
        uint gridDepth,
        uint slice,
        uint particleCount,
        Vector3 gridOrigin,
        float gridSpacing,
        float valueRange,
        uint eventCapacity,
        uint spawnCapacity)
    {
        OutputWidth = outputWidth;
        OutputHeight = outputHeight;
        GridWidth = gridWidth;
        GridHeight = gridHeight;
        GridDepth = gridDepth;
        Slice = slice;
        ParticleCount = particleCount;
        GridOrigin = gridOrigin;
        GridSpacing = gridSpacing;
        ValueRange = valueRange;
        EventCapacity = eventCapacity;
        SpawnCapacity = spawnCapacity;
    }

    /// <summary>Rendered image width in pixels.</summary>
    public uint OutputWidth { get; }
    /// <summary>Rendered image height in pixels.</summary>
    public uint OutputHeight { get; }
    /// <summary>Number of columns in the grid.</summary>
    public uint GridWidth { get; }
    /// <summary>Number of rows in the grid.</summary>
    public uint GridHeight { get; }
    /// <summary>Number of depth slices in the grid.</summary>
    public uint GridDepth { get; }
    /// <summary>Depth slice to visualize.</summary>
    public uint Slice { get; }
    /// <summary>Number of particle slots to draw from the particle SRV.</summary>
    public uint ParticleCount { get; }
    /// <summary>World-space position of grid cell (0, 0, 0).</summary>
    public Vector3 GridOrigin { get; }
    /// <summary>World-space distance between grid cells.</summary>
    public float GridSpacing { get; }
    /// <summary>Absolute vector magnitude displayed at full channel intensity.</summary>
    public float ValueRange { get; }
    /// <summary>Event capacity used to scale the event and dropped-event bars.</summary>
    public uint EventCapacity { get; }
    /// <summary>Spawn capacity used to scale the spawned and dropped-spawn bars.</summary>
    public uint SpawnCapacity { get; }
}
