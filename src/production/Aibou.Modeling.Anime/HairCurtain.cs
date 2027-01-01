using Aibou.Rendering.Anime;

namespace Aibou.Modeling.Anime;

/// <summary>Back sheets defined by (height, half-width, back, edge, wrap degrees), taper and widest-depth tables.
/// Each tip height produces one strip with a contrasting inner surface.</summary>
public sealed record HairCurtain(double[][] Drape, double[][] Taper, double[][] Widest, double[] Tips, float[][] Highlights);
