using Aibou.Shaders;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

/// <summary>Counter-based sampling shared by both reference transports.</summary>
[ShaderModule("Aibou/PathRandom")]
internal static partial class PathRandom
{
    internal static uint Mix(uint value)
    {
        uint x = value ^ (value >> 16);
        x = x * 0x7feb352du;
        x = x ^ (x >> 15);
        x = x * 0x846ca68bu;
        return x ^ (x >> 16);
    }

    internal static float Value(uint seed, uint dimension)
    {
        uint bits = Mix(seed + 0x9e3779b9u * (dimension + 1u));
        return (float)(bits >> 8) * (1.0f / 16777216.0f);
    }
}
