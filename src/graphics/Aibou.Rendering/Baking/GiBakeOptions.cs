using Aibou.Rendering.Lighting;

namespace Aibou.Rendering.Baking;

/// <summary>Configuration for offline lightmap and SH-L1 irradiance probe baking.</summary>
public readonly record struct GiBakeOptions(
    int SamplesPerTexel = 32,
    int SamplesPerProbe = 64,
    int MaxBounces = 3,
    int DilationPasses = 4,
    uint Seed = 1337u,
    DirectionalLight? SunLight = null)
{
    /// <summary>Validates option ranges.</summary>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SamplesPerTexel);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SamplesPerProbe);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxBounces);
        ArgumentOutOfRangeException.ThrowIfNegative(DilationPasses);
    }
}
