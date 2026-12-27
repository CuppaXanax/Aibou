namespace Aibou.Vfx;

/// <summary>Distance-based VFX scalability selection.</summary>
public readonly record struct VfxScalabilityResult(
    bool IsVisible, int Tier, float EmissionRateScale, float ParticleBudgetScale, int RibbonSegmentStep, float Distance);
