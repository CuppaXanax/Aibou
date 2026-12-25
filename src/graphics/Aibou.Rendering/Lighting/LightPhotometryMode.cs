namespace Aibou.Rendering;

/// <summary>Chooses whether a light uses its legacy artistic scale or physical photometric units.</summary>
public enum LightPhotometryMode
{
    /// <summary>Use the existing renderer-specific intensity and attenuation behavior.</summary>
    Legacy,

    /// <summary>Interpret directional intensity as lux and local intensity as candela.</summary>
    Physical
}
