using Aibou.RHI;

namespace Aibou.Rendering.Shaders;

internal static class ShaderSourcePathResolver
{
    public static string Resolve(string logicalPath, RHIShaderTarget target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPath);
        if (logicalPath.StartsWith("Hlsl/", StringComparison.OrdinalIgnoreCase)
            || logicalPath.StartsWith("Wgsl/", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A logical shader path must not include a language directory.", nameof(logicalPath));
        }

        if (logicalPath.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase)
            || logicalPath.EndsWith(".wgsl", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A logical shader path must not include a language extension.", nameof(logicalPath));
        }

        if (target.IsHlsl)
        {
            return $"Hlsl/{logicalPath}.hlsl";
        }

        if (target.IsWgsl)
        {
            return $"Wgsl/{logicalPath}.wgsl";
        }

        throw new NotSupportedException($"Shader target language '{target.Language}' is not supported.");
    }
}
