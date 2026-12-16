namespace Aibou.Rhi;

/// <summary>Describes the shader language and profile selected for an RHI device.</summary>
public readonly struct RhiShaderTarget
{
    /// <summary>Creates a shader target.</summary>
    public RhiShaderTarget(RhiShaderLanguage language, string profile)
    {
        Language = language;
        Profile = profile;
    }

    /// <summary>Gets the selected shader language.</summary>
    public RhiShaderLanguage Language { get; }
    /// <summary>Gets the selected shader profile.</summary>
    public string Profile { get; }

    /// <summary>Gets the default Shader Model 6.6 HLSL target.</summary>
    public static RhiShaderTarget Hlsl6_6 => new(RhiShaderLanguage.Hlsl, "6_6");
    /// <summary>Gets the browser shading-language target.</summary>
    public static RhiShaderTarget Wgsl => new(RhiShaderLanguage.Wgsl, "wgsl");

    /// <summary>Gets whether this target emits HLSL.</summary>
    public bool IsHlsl => Language == RhiShaderLanguage.Hlsl;
    /// <summary>Gets whether this target emits the browser shading language.</summary>
    public bool IsWgsl => Language == RhiShaderLanguage.Wgsl;
}
