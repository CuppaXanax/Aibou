namespace Aibou.Drawing;

/// <summary>Capabilities offered by a drawing target.</summary>
[Flags]
public enum DrawingTargetCapabilities
{
    /// <summary>No target capabilities.</summary>
    None = 0,
    /// <summary>CPU data reads are supported.</summary>
    CpuRead = 1,
    /// <summary>CPU data writes are supported.</summary>
    CpuWrite = 2,
    /// <summary>Drawing into the target is supported.</summary>
    GpuRender = 4,
    /// <summary>Sampling from the target is supported.</summary>
    GpuSample = 8,
    /// <summary>Target contents can be read back.</summary>
    Readback = 16,
    /// <summary>Partial region updates are supported.</summary>
    RegionUpdate = 32
}
