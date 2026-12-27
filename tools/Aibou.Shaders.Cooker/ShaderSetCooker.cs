using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.Shaders.Contracts;

namespace Aibou.Shaders.Cooker;

/// <summary>Compiles a declared shader set into one deterministic backend archive.</summary>
public static class ShaderSetCooker
{
    /// <summary>
    /// Compiles all enumerated pipeline stages, declared extras and generated module entries using the supplied backend compiler.
    /// The caller chooses <c>dxil</c>/<see cref="RHIShaderTarget.Hlsl6_6"/>,
    /// <c>spirv</c>/<see cref="RHIShaderTarget.Hlsl6_6"/>, or <c>wgsl</c>/<see cref="RHIShaderTarget.Wgsl"/>.
    /// </summary>
    public static byte[] Cook(
        ShaderSet shaderSet,
        string format,
        RHIShaderTarget target,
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

        ShaderVariantPlan plan = shaderSet.PlanPipelineVariants();
        HashSet<PipelineVariantKey> plannedPipelines = [];
        foreach (ShaderVariantPlanEntry entry in plan.Entries)
        {
            plannedPipelines.Add(entry.Key);
            foreach (ShaderStageRequest stage in entry.Stages)
            {
                Compile(cache, entry.Key, stage.Stage);
            }
        }

        // Explicit dynamic pipeline extras are intentionally outside the finite Cartesian plan.
        foreach (PipelineVariantKey pipeline in shaderSet.DeclaredExtraPipelineVariants)
        {
            if (!plannedPipelines.Add(pipeline))
            {
                continue;
            }

            ShaderAsset shader = shaderSet.TryGetShader(pipeline.ShaderId, out ShaderAsset? asset)
                ? asset!
                : throw new InvalidOperationException($"ShaderAsset id {pipeline.ShaderId} is not declared in the shader set.");
            ShaderPassSource pass = shader.GetPass(pipeline.Pass)
                ?? throw new InvalidOperationException($"Shader '{shader.Name}' does not define pass '{pipeline.Pass}'.");
            foreach (ShaderStageRequest stage in ShaderProgramLinker.ResolveStages(
                pipeline.Pass,
                pass,
                in pipeline.Permutation))
            {
                Compile(cache, pipeline, stage.Stage);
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
            ShaderContract contract = extra.Module.Contract ??
                throw new InvalidOperationException($"Generated shader module '{extra.Module.Name}' has no typed contract.");
            GeneratedShaderEntry entry = extra.Module.FindEntry(extra.EntryPoint)!;
            ShaderEntryReference entryReference = new(
                Guid.Parse(contract.AssetId), Guid.Parse(entry.AssetId), entry.Stage);
            ShaderCompileRequest request = extra.Module.CreateShaderCompileRequest(
                target,
                entryReference,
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
