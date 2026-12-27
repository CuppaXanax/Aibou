using Aibou.RHI;
using Aibou.Shaders;

namespace Aibou.Rendering.Shaders;

/// <summary>UI shader module and compiler requests shared by runtime and cooker.</summary>
public static class UiOverlayShaders
{
    /// <summary>Looks up a shader owned by the UI assembly.</summary>
    public static GeneratedShaderModule? FindModule(string name) =>
        UiOverlay.Name == name ? UiOverlay : null;

    /// <summary>Gets the UI overlay module.</summary>
    public static GeneratedShaderModule UiOverlay => BuiltIn.UiOverlayShader.Module;

    /// <summary>
    /// Language-neutral shader source path for the built-in UI overlay pass.
    /// </summary>
    public const string UiOverlayLogicalPath = "Passes/UiOverlay";

    /// <summary>Returns the vertex and pixel requests used by <see cref="Aibou.Rendering.Passes.UiOverlayPass"/>.</summary>
    public static IReadOnlyList<ShaderCompileRequest> Requests(
        RHIShaderTarget target,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null)
    {
        return RendererBuiltInShaderRequests.Pair(
            BuiltIn.UiOverlayShader.Module,
            BuiltIn.UiOverlayShader.Entries.UiVS,
            BuiltIn.UiOverlayShader.Entries.UiPS,
            target,
            "AibouUi",
            overrides,
            fallback);
    }
}
