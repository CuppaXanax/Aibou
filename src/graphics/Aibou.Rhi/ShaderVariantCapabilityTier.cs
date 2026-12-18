namespace Aibou.Rhi;

/// <summary>One hardware capability set represented by a cooked shader archive.</summary>
public readonly struct ShaderVariantCapabilityTier
{
    /// <summary>Gets the stable name of this capability set.</summary>
    public string Name { get; }

    /// <summary>Gets whether mesh shaders are supported.</summary>
    public bool MeshShaders { get; }

    /// <summary>Gets whether ray tracing is supported.</summary>
    public bool RayTracing { get; }

    /// <summary>Gets whether Shader Model 6.6 is supported.</summary>
    public bool ShaderModel66 { get; }

    /// <summary>Creates a named renderer capability tier.</summary>
    public ShaderVariantCapabilityTier(string name, bool meshShaders, bool rayTracing, bool shaderModel66)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        MeshShaders = meshShaders;
        RayTracing = rayTracing;
        ShaderModel66 = shaderModel66;
    }
}
