namespace Aibou.Rendering.Shaders;

/// <summary>One rejected path from a shader variant plan.</summary>
public sealed record ShaderSurfaceUnsupportedPathDiagnostic(string Path, string Reason);
