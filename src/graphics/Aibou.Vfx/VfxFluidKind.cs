namespace Aibou.Vfx;

/// <summary>Selects the visual fluid simulation model and display shading mode.</summary>
public enum VfxFluidKind
{
    /// <summary>Buoyant incompressible smoke plume with tinted density (RGB) and temperature (W).</summary>
    Smoke = 0,
    /// <summary>Incompressible swirling dye with colored pigment (RGB) and opacity/density (W).</summary>
    Ink = 1,
    /// <summary>Buoyant combusting flame with fuel (X), temperature (Y), smoke (Z), and ember glow (W).</summary>
    Fire = 2,
    /// <summary>2D damped shallow-water ripple heightfield with height (X), previous height (Y), and slope (ZW).</summary>
    Ripples = 3
}
