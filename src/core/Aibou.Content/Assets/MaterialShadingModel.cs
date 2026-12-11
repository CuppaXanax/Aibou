using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public enum MaterialShadingModel : byte
{
    PbrMetallicRoughness = 0,
    MToon = 1,
    Unlit = 2,
    Custom = 3
}
