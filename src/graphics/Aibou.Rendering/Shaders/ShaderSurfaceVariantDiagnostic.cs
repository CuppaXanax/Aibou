namespace Aibou.Rendering.Shaders;

/// <summary>An actual cached pipeline variant for a registered surface and the reason encoded by its key.</summary>
public sealed record ShaderSurfaceVariantDiagnostic(PipelineVariantKey Key, string SelectionReason);
