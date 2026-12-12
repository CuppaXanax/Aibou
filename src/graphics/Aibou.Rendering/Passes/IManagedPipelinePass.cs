namespace Aibou.Rendering.Passes;

internal interface IManagedPipelinePass : IDisposable
{
    void Initialize(RendererSubsystem renderer, string? customPostHlsl = null);
}
