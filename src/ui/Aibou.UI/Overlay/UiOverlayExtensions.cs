using Aibou.Core.Hosting;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering;

/// <summary>Registers the optional immediate mode UI renderer.</summary>
public static class UiOverlayExtensions
{
    /// <summary>
    /// Registers <see cref="Passes.UiOverlayPass"/> both as an injectable singleton and as an <see cref="RenderPassStage.Overlay"/> render pass.
    /// </summary>
    public static AibouHostBuilder AddUiOverlay(this AibouHostBuilder builder, int maxQuads = Passes.UiOverlayPass.MaxQuads)
    {
        Passes.UiOverlayPass.ValidateCapacity(maxQuads, nameof(maxQuads));
        builder.AddSingleton(sp => new Passes.UiOverlayPass(
            sp.GetRequiredService<IRHIDevice>(),
            maxQuads,
            sp.GetService<IShaderCompiler>(),
            sp.GetService<IShaderSourceProvider>()));
        builder.AddSingleton<IRenderPass>(sp => sp.GetRequiredService<Passes.UiOverlayPass>());
        builder.AddSingleton<IAibouRunCheck>(sp => new OverlayRunCheck(sp.GetRequiredService<Passes.UiOverlayPass>()));
        return builder;
    }

    private sealed class OverlayRunCheck(Passes.UiOverlayPass overlay) : IAibouRunCheck
    {
        public string Name => "Aibou.UI";

        public AibouRunCheckResult Verify() => overlay.DroppedQuadsLastFrame == 0
            ? new(true, "UI overlay submitted all quads")
            : new(false, $"UI overlay dropped {overlay.DroppedQuadsLastFrame} quad(s) in the final frame");
    }
}
