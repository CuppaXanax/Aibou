using Aibou.Rendering.Anime;

namespace Aibou.Modeling.Anime;

/// <summary>Mirrored temple ribbons, with optional clearance from torso sections in metres.</summary>
public sealed record HairLocks(double[][] Inner, double[][] Outer, double[][] Profile,
    float[][] Highlights, float ProfileFlare, double[][]? Torso = null);
