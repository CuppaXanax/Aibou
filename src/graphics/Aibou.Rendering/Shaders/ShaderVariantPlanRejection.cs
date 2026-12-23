namespace Aibou.Rendering.Shaders;

/// <summary>Explains why one Cartesian-product candidate was not included.</summary>
public sealed record ShaderVariantPlanRejection(
    string Axis,
    string Choice,
    string Reason);
