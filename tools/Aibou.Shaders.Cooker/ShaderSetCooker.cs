using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Shaders.Cooker;

/// <summary>Compiles a declared shader set into one deterministic backend archive.</summary>
public static class ShaderSetCooker
{
    /// <summary>
    /// Compiles all enumerated pipeline stages, declared extras and generated module entries using the supplied backend compiler.
    /// The caller chooses <c>dxil</c>/<see cref="RhiShaderTarget.Hlsl6_6"/>,
    /// <c>spirv</c>/<see cref="RhiShaderTarget.Hlsl6_6"/>, or <c>wgsl</c>/<see cref="RhiShaderTarget.Wgsl"/>.
    /// </summary>
    public static byte[] Cook(
        ShaderSet shaderSet,
        string format,
        RhiShaderTarget target,
        IShaderSourceProvider sources,
        IShaderCompiler compiler,
        ShaderVariantArchiveMetadata? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(shaderSet);
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(compiler);
        bool isWgsl = format.Equals("wgsl", StringComparison.OrdinalIgnoreCase);
        bool isHlslBackend = format.Equals("dxil", StringComparison.OrdinalIgnoreCase) ||
            format.Equals("spirv", StringComparison.OrdinalIgnoreCase);
        if ((!isWgsl && !isHlslBackend) || (isWgsl && !target.IsWgsl) || (isHlslBackend && !target.IsHlsl))
        {
            throw new ArgumentException($"Shader target '{target.Language}' does not match archive format '{format}'.", nameof(target));
        }

        ShaderVariantArchive archive = ShaderVariantArchive.Capture(format, compiler, metadata);
        ShaderPreprocessor preprocessor = new(sources);
        ShaderVariantCache cache = new(
            archive,
            preprocessor,
            sources,
            shaderSet.GetShader,
            target);

        foreach (PipelineVariantKey pipeline in shaderSet.EnumeratePipelineVariants())
        {
            ShaderAsset shader = shaderSet.TryGetShader(pipeline.ShaderId, out ShaderAsset? asset)
                ? asset!
                : throw new InvalidOperationException($"ShaderAsset id {pipeline.ShaderId} is not declared in the shader set.");
            ShaderPassSource pass = shader.GetPass(pipeline.Pass)
                ?? throw new InvalidOperationException($"Shader '{shader.Name}' does not define pass '{pipeline.Pass}'.");

            if (pipeline.Pass == ShaderPassId.MeshletForward)
            {
                if (!string.IsNullOrEmpty(pass.AmplificationEntryPoint))
                {
                    Compile(cache, pipeline, ShaderStage.Amplification);
                }
                Compile(cache, pipeline, ShaderStage.Mesh);
                if (!string.IsNullOrEmpty(pass.PixelEntryPoint))
                {
                    Compile(cache, pipeline, ShaderStage.Pixel);
                }
            }
            else
            {
                Compile(cache, pipeline, ShaderStage.Vertex);
                bool hasPixel = !string.IsNullOrEmpty(pass.PixelEntryPoint)
                    && (pipeline.Pass != ShaderPassId.ShadowCaster ||
                        (pipeline.Permutation.FeatureFlags & ShaderFeatureFlags.AlphaTest) != 0);
                if (hasPixel)
                {
                    Compile(cache, pipeline, ShaderStage.Pixel);
                }
            }
        }

        foreach (ShaderSetExtraShaderVariant extra in shaderSet.DeclaredExtraShaderVariants)
        {
            shaderSet.ValidateShader(extra.Key.ShaderId, "extra shader variant");
            _ = cache.GetOrCompile(extra.Key);
        }
        foreach (ShaderCompileRequest request in shaderSet.BuiltInRequests)
        {
            _ = archive.Compile(request);
        }
        foreach (ShaderSetExtraRequest extra in shaderSet.DeclaredExtraRequests)
        {
            _ = archive.Compile(extra.Request);
        }
        foreach (ShaderSetExtraGeneratedShaderEntry extra in shaderSet.DeclaredExtraGeneratedShaderEntries)
        {
            ShaderCompileRequest request = extra.Module.CreateShaderCompileRequest(
                target,
                extra.EntryPoint,
                extra.RequestName,
                extra.Defines);
            _ = archive.Compile(request);
        }

        return archive.ToArray();
    }

    private static void Compile(ShaderVariantCache cache, PipelineVariantKey pipeline, ShaderStage stage)
    {
        ShaderVariantKey key = new(pipeline.ShaderId, pipeline.Pass, stage, pipeline.Permutation);
        _ = cache.GetOrCompile(key);
    }
}
