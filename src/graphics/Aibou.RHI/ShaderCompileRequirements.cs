namespace Aibou.RHI;

/// <summary>Describes device capabilities required before a shader request can be selected.</summary>
[Flags]
public enum ShaderCompileRequirements
{
    /// <summary>No optional device capabilities are required.</summary>
    None = 0,
    /// <summary>Shader Model 6.6 support is required.</summary>
    ShaderModel66 = 1 << 0,
    /// <summary>Hardware ray tracing support is required.</summary>
    RayTracing = 1 << 1,
    /// <summary>Bindless resource access is required.</summary>
    BindlessResources = 1 << 2
}
