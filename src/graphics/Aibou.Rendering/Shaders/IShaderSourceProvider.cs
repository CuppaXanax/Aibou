namespace Aibou.Rendering.Shaders;

/// <summary>
/// Provides logical shader source files (HLSL, WGSL, and include headers) to <see cref="ShaderPreprocessor"/>.
/// </summary>
public interface IShaderSourceProvider
{
    /// <summary>
    /// Attempts to synchronously read the shader source at <paramref name="logicalPath"/>.
    /// </summary>
    bool TryReadSource(string logicalPath, out string source);

    /// <summary>
    /// Asynchronously reads the shader source at <paramref name="logicalPath"/>, returning <see langword="null"/> if not found.
    /// </summary>
    ValueTask<string?> ReadSourceAsync(string logicalPath, CancellationToken cancellationToken = default)
    {
        return TryReadSource(logicalPath, out string src)
            ? ValueTask.FromResult<string?>(src)
            : ValueTask.FromResult<string?>(null);
    }
}
