namespace Aibou.Rendering;

/// <summary>Capabilities of one renderer tier selected by runtime feature detection.</summary>
public readonly struct RendererShaderTier
{
    /// <summary>Gets the stable name of this capability tier.</summary>
    public string Name { get; }
    /// <summary>Gets whether mesh-shader pipelines are enabled in this tier.</summary>
    public bool MeshShaders { get; }
    /// <summary>Gets whether ray-tracing requests are enabled in this tier.</summary>
    public bool RayTracing { get; }
    /// <summary>Gets whether the tier requires Shader Model 6.6.</summary>
    public bool ShaderModel66 { get; }
    /// <summary>Gets whether the tier supports bindless shader resources.</summary>
    public bool BindlessResources { get; }

    /// <summary>Initializes a renderer capability tier.</summary>
    /// <param name="name">The stable tier name.</param>
    /// <param name="meshShaders">Whether the tier enables mesh shaders.</param>
    /// <param name="rayTracing">Whether the tier enables ray tracing.</param>
    /// <param name="shaderModel66">Whether the tier requires Shader Model 6.6.</param>
    /// <remarks>The four-argument compatibility overload treats Shader Model 6.6 as bindless-capable.</remarks>
    public RendererShaderTier(
        string name,
        bool meshShaders = false,
        bool rayTracing = false,
        bool shaderModel66 = false)
        : this(name, meshShaders, rayTracing, shaderModel66, shaderModel66)
    {
    }

    /// <summary>Initializes a renderer capability tier with explicit bindless support.</summary>
    /// <param name="name">The stable tier name.</param>
    /// <param name="meshShaders">Whether the tier enables mesh-shader pipelines.</param>
    /// <param name="rayTracing">Whether the tier enables ray tracing.</param>
    /// <param name="shaderModel66">Whether the tier requires Shader Model 6.6.</param>
    /// <param name="bindlessResources">Whether the tier supports bindless shader resources.</param>
    public RendererShaderTier(
        string name,
        bool meshShaders,
        bool rayTracing,
        bool shaderModel66,
        bool bindlessResources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        MeshShaders = meshShaders;
        RayTracing = rayTracing;
        ShaderModel66 = shaderModel66;
        BindlessResources = bindlessResources;
    }
}
