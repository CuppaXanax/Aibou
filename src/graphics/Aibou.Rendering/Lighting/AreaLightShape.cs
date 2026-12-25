namespace Aibou.Rendering;

/// <summary>Surface geometry used by a physical area light.</summary>
public enum AreaLightShape
{
    /// <summary>A planar rectangular emitter in its local XY plane.</summary>
    Rectangle,
    /// <summary>A planar circular emitter in its local XY plane.</summary>
    Disk,
    /// <summary>A cylindrical emitter that radiates from its lateral surface.</summary>
    Tube
}
