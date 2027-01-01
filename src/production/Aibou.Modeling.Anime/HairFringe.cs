using System.Numerics;

using Aibou.Rendering.Anime;

namespace Aibou.Modeling.Anime;

/// <summary>Paired edge splines in drawing pixels, ink starts, profile offsets and pale patches.
/// An optional underside gives the depth span of the centre part by height, all in millimetres.</summary>
public sealed record HairFringe(double[][][] Left, double[][][] Right, double[][] Comb,
    double[][] Setback, double[][] Falloff, double[][] Outward, float[][] Highlights,
    Vector3 ProfileDrop, double[][]? Underside = null);
