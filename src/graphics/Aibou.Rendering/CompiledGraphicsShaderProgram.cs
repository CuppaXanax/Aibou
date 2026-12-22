using Aibou.Rhi;

namespace Aibou.Rendering;

/// <summary>Compiled stages selected from one typed graphics program composition.</summary>
public sealed record CompiledGraphicsShaderProgram(
    string VertexEntryPoint,
    string PixelEntryPoint,
    ShaderCompileResult VertexShader,
    ShaderCompileResult PixelShader);
