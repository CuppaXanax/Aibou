namespace Aibou.RHI;

/// <summary>Describes the shader language and profile selected for an RHI device.</summary>
public readonly struct RHIShaderTarget
{
    /// <summary>Creates a shader target.</summary>
    public RHIShaderTarget(RHIShaderLanguage language, string profile)
    {
        Language = language;
        Profile = profile;
    }

    /// <summary>Gets the selected shader language.</summary>
    public RHIShaderLanguage Language { get; }
    /// <summary>Gets the selected shader profile.</summary>
    public string Profile { get; }

    /// <summary>Gets the default Shader Model 6.6 HLSL target.</summary>
    public static RHIShaderTarget Hlsl6_6 => new(RHIShaderLanguage.Hlsl, "6_6");
    /// <summary>Gets the browser shading-language target.</summary>
    public static RHIShaderTarget Wgsl => new(RHIShaderLanguage.Wgsl, "wgsl");

    /// <summary>Gets whether this target emits HLSL.</summary>
    public bool IsHlsl => Language == RHIShaderLanguage.Hlsl;
    /// <summary>Gets whether this target emits the browser shading language.</summary>
    public bool IsWgsl => Language == RHIShaderLanguage.Wgsl;
}
