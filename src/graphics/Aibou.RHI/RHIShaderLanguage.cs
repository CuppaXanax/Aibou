namespace Aibou.RHI;

/// <summary>Identifies the source language used by an RHI shader target.</summary>
public enum RHIShaderLanguage : byte
{
    /// <summary>High-Level Shading Language.</summary>
    Hlsl = 0,
    /// <summary>Browser shading language.</summary>
    Wgsl = 1
}
