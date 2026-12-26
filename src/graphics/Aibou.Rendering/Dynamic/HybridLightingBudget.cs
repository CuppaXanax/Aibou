namespace Aibou.Rendering.Dynamic;

/// <summary>Diffuse transport resolution and worst-case work per receiver. Null on renderer options preserves full path tracing.</summary>
public sealed record HybridLightingBudget(uint Width, uint Height, uint Bounces, uint Candidates, uint RefreshPeriod)
{
    /// <summary>Sets output, raster, and transport dimensions and returns the synchronized frame target in milliseconds.</summary>
    public static double Configure1080p(RendererOptions options, HybridLightingMode mode)
    {
        (uint rasterWidth, uint rasterHeight, HybridLightingBudget budget, double target) = mode switch
        {
            HybridLightingMode.Performance => (640u, 360u, new HybridLightingBudget(160, 90, 1, 2, 4), 16.67),
            HybridLightingMode.Quality => (960u, 540u, new HybridLightingBudget(320, 180, 1, 4, 2), 33.33),
            HybridLightingMode.Native => (0u, 0u, new HybridLightingBudget(480, 270, 1, 4, 2), 50.0),
            HybridLightingMode.Cinematic => (0u, 0u, new HybridLightingBudget(1920, 1080, 4, 8, 1), 100.0),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        options.Width = 1920;
        options.Height = 1080;
        options.InternalWidth = rasterWidth;
        options.InternalHeight = rasterHeight;
        options.EnableTaa = options.EnableTemporalJitter = options.EnableDynamicLighting = true;
        // Keep RT on indirect lighting; avoid a second ray scene for the tightest
        // budgets. Screen-space reflections still use the environment on misses.
        options.HybridReflectionRayQueries = mode is HybridLightingMode.Quality or HybridLightingMode.Cinematic;
        options.HybridLighting = budget;
        return target;
    }

    internal void Validate(uint width, uint height)
    {
        if (Width == 0 || Height == 0 || Width > width || Height > height ||
            Bounces is < 1 or > 4 || Candidates is < 1 or > 8 || RefreshPeriod is not (1 or 2 or 4 or 8))
        {
            throw new ArgumentException("Hybrid lighting requires a positive resolution within the raster extent, 1–4 bounces, 1–8 candidates and a 1, 2, 4 or 8 frame refresh period.");
        }
    }
}
