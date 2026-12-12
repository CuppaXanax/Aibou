namespace Aibou.Rendering.Materials;

/// <summary>Defines how the illustration lighting map's alpha channel affects toon shading.</summary>
public enum IlmChannelLayout
{
    /// <summary>Alpha chooses the ramp row without modifying the terminator.</summary>
    Genshin = 0,

    /// <summary>Alpha is a UV-space ink mask applied to the entire albedo.</summary>
    GuiltyGear = 1,

    /// <summary>Alpha is reserved for custom shader graphs.</summary>
    Custom = 2
}
