namespace Aibou.Rendering.Shaders;

/// <summary>A normalized pipeline key and the stages selected by the shared linker.</summary>
public sealed record ShaderVariantPlanEntry(
    PipelineVariantKey Key,
    IReadOnlyList<ShaderStageRequest> Stages);
