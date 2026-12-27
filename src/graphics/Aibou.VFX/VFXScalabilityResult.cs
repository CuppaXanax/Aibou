namespace Aibou.VFX;

/// <summary>Distance-based VFX scalability selection.</summary>
public readonly record struct VFXScalabilityResult(
    bool IsVisible, int Tier, float EmissionRateScale, float ParticleBudgetScale, int RibbonSegmentStep, float Distance);
