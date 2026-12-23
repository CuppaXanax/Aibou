using System.Security.Cryptography;
using System.Text;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Rendering.Shaders;

/// <summary>Centralizes shader pass composition and target-specific source policy.</summary>
public static class ShaderProgramLinker
{
    /// <summary>
    /// Resolves the ordered stage requests for a pass and normalized material permutation.
    /// </summary>
    /// <param name="passId">The logical rendering pass.</param>
    /// <param name="pass">The pass source and declared entry points.</param>
    /// <param name="permutation">The normalized shader permutation.</param>
    /// <returns>The linked stage requests in pipeline order.</returns>
    public static ShaderStageRequest[] ResolveStages(
        ShaderPassId passId,
        ShaderPassSource pass,
        in ShaderPermutationKey permutation)
    {
        ArgumentNullException.ThrowIfNull(pass);

        if (pass.PipelineKind == RhiPipelineKind.Compute)
        {
            throw new NotSupportedException(
                $"Shader pass '{passId}' is a compute program, but a graphics pass was requested.");
        }

        if (passId == ShaderPassId.MeshletForward || pass.PipelineKind == RhiPipelineKind.Mesh)
        {
            var stages = new List<ShaderStageRequest>(3);
            AddOptional(stages, ShaderStage.Amplification, pass.AmplificationEntryPoint);
            AddRequired(stages, ShaderStage.Mesh, pass.MeshEntryPoint);
            AddOptional(stages, ShaderStage.Pixel, pass.PixelEntryPoint);
            return [.. stages];
        }

        var graphicsStages = new List<ShaderStageRequest>(2);
        AddRequired(graphicsStages, ShaderStage.Vertex, pass.VertexEntryPoint);
        if (passId == ShaderPassId.ShadowCaster)
        {
            if ((permutation.FeatureFlags & ShaderFeatureFlags.AlphaTest) != 0)
            {
                AddRequired(graphicsStages, ShaderStage.Pixel, pass.PixelEntryPoint);
            }
        }
        else
        {
            AddOptional(graphicsStages, ShaderStage.Pixel, pass.PixelEntryPoint);
        }

        return [.. graphicsStages];
    }

    /// <summary>Resolves the source path for a pass and backend target.</summary>
    /// <param name="pass">The pass source.</param>
    /// <param name="target">The requested shader target.</param>
    /// <returns>The target-specific source path.</returns>
    public static string ResolveSourcePath(ShaderPassSource pass, RhiShaderTarget target)
    {
        ArgumentNullException.ThrowIfNull(pass);
        return pass.ResolvePath(target);
    }

    /// <summary>
    /// Resolves the virtual surface include for a shader asset without substituting another asset's surface.
    /// </summary>
    /// <param name="asset">The shader asset whose surface is referenced.</param>
    /// <param name="target">The requested shader target.</param>
    /// <returns>The virtual include map for the asset's declared surface.</returns>
    public static IReadOnlyDictionary<string, string> ResolveSurfaceIncludes(
        ShaderAsset asset,
        RhiShaderTarget target)
    {
        ArgumentNullException.ThrowIfNull(asset);

        var includes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(asset.SurfacePath))
        {
            return includes;
        }

        if (!target.IsHlsl && !target.IsWgsl)
        {
            throw new NotSupportedException($"Shader target language '{target.Language}' is not supported.");
        }

        string surfacePath = ShaderLibrary.ResolveSurfacePath(asset.SurfacePath, target.IsWgsl);
        includes.Add("AibouSurface", surfacePath);
        return includes;
    }

    /// <summary>Returns the minimum stable compile profile needed for a linked stage.</summary>
    /// <param name="target">The requested shader target.</param>
    /// <param name="stage">The selected shader stage.</param>
    /// <param name="requiredFeatures">Features required by the pass or selected stage.</param>
    /// <returns>The minimum stable compiler profile.</returns>
    public static string ResolveMinimumProfile(
        RhiShaderTarget target,
        ShaderStage stage,
        ShaderFeature requiredFeatures) =>
        Aibou.Shaders.ShaderEntryCompiler.GetStableCompileProfile(target, stage, requiredFeatures);

    internal static ShaderProgramKey? CreateProgramKey(
        ShaderAsset asset,
        ShaderPassSource pass,
        in ShaderPermutationKey permutation,
        RhiShaderTarget target,
        string targetProfile)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(pass);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetProfile);

        ShaderProgramKeyMetadata? metadata = pass.ProgramKeyMetadata;
        if (metadata is null)
        {
            return null;
        }

        string? generatedDependencies = target.IsWgsl
            ? metadata.WgslDependencyFingerprint
            : target.IsHlsl
                ? metadata.HlslDependencyFingerprint
                : null;
        if (generatedDependencies is null)
        {
            return null;
        }

        var dependencyParts = new List<string>(3)
        {
            generatedDependencies,
            BuiltInShaders.DependencyFingerprint
        };
        if (!string.IsNullOrWhiteSpace(asset.SurfacePath))
        {
            string? surfaceFingerprint = target.IsWgsl
                ? asset.WgslSurfaceFingerprint
                : target.IsHlsl
                    ? asset.HlslSurfaceFingerprint
                    : null;
            if (surfaceFingerprint is null)
            {
                return null;
            }

            dependencyParts.Add(surfaceFingerprint);
        }

        return new ShaderProgramKey(
            metadata.ProgramIdentity,
            FormattableString.Invariant($"features={permutation.Features:X8};shading={permutation.ShadingModel:X2}"),
            target.IsWgsl ? "wgsl" : "hlsl",
            targetProfile,
            metadata.LayoutFingerprint,
            metadata.SchemaVersion,
            FingerprintDependencies(dependencyParts));
    }

    /// <summary>Resolves one requested stage, rejecting stages not present in the linked pass.</summary>
    /// <param name="passId">The logical rendering pass.</param>
    /// <param name="pass">The pass source and declared entry points.</param>
    /// <param name="permutation">The normalized shader permutation.</param>
    /// <param name="stage">The stage to resolve.</param>
    /// <returns>The linked stage request.</returns>
    public static ShaderStageRequest ResolveStage(
        ShaderPassId passId,
        ShaderPassSource pass,
        in ShaderPermutationKey permutation,
        ShaderStage stage)
    {
        ShaderStageRequest[] stages = ResolveStages(passId, pass, in permutation);
        for (int i = 0; i < stages.Length; i++)
        {
            if (stages[i].Stage == stage)
            {
                return stages[i];
            }
        }

        throw new InvalidOperationException(
            $"Shader pass '{passId}' does not link a {stage} stage for the selected permutation.");
    }

    private static void AddRequired(List<ShaderStageRequest> stages, ShaderStage stage, string entryPoint)
    {
        if (string.IsNullOrWhiteSpace(entryPoint))
        {
            throw new InvalidOperationException($"A linked {stage} shader stage requires an entry point.");
        }

        stages.Add(new ShaderStageRequest(stage, entryPoint));
    }

    private static void AddOptional(List<ShaderStageRequest> stages, ShaderStage stage, string? entryPoint)
    {
        if (!string.IsNullOrWhiteSpace(entryPoint))
        {
            stages.Add(new ShaderStageRequest(stage, entryPoint));
        }
    }

    private static string FingerprintDependencies(IEnumerable<string> dependencies)
    {
        using MemoryStream bytes = new();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("AibouMaterialDependencies/v1");
            foreach (string dependency in dependencies)
            {
                writer.Write(dependency);
            }
        }

        return Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)));
    }
}
