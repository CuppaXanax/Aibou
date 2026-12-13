using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Specifies material shading model values.</summary>
public enum MaterialShadingModel : byte
{
    /// <summary>The PBR metallic roughness option.</summary>
    PbrMetallicRoughness = 0,
    /// <summary>The m toon option.</summary>
    MToon = 1,
    /// <summary>The unlit option.</summary>
    Unlit = 2,
    /// <summary>The custom option.</summary>
    Custom = 3
}
