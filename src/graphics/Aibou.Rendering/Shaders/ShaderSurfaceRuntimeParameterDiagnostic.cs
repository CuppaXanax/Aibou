namespace Aibou.Rendering.Shaders;

/// <summary>The live custom-row value for one declared surface parameter.</summary>
public sealed record ShaderSurfaceRuntimeParameterDiagnostic(
    string Name,
    int Row,
    bool IsVector,
    float X,
    float Y,
    float Z,
    float W);
