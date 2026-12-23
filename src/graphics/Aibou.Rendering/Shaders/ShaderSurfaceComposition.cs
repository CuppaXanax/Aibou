using Aibou.Rhi;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Shaders.Generated;

namespace Aibou.Rendering.Shaders;

internal sealed class ShaderSurfaceComposition
{
    private readonly (ShaderPassId Pass, ShaderProgramReference Program, ShaderPassSource Source)[] _overrides;

    private ShaderSurfaceComposition(
        string name,
        ShaderSurfaceDescriptor descriptor,
        ShaderAsset family,
        (ShaderPassId Pass, ShaderProgramReference Program, ShaderPassSource Source)[] overrides)
    {
        Name = name;
        Descriptor = descriptor;
        Family = family;
        _overrides = overrides;
    }

    public string Name { get; }
    public ShaderSurfaceDescriptor Descriptor { get; }
    public ShaderAsset Family { get; }

    public static ShaderSurfaceComposition Resolve(
        ShaderSurfaceReference surface,
        GeneratedShaderModule module,
        IEnumerable<ShaderAsset> shaders)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(shaders);
        if (surface.ContractAssetId == Guid.Empty || surface.SurfaceId == Guid.Empty)
        {
            throw new ArgumentException("A typed surface reference must have non-empty stable IDs.", nameof(surface));
        }

        ShaderContract contract = module.Contract
            ?? throw new ArgumentException($"Generated shader module '{module.Name}' has no typed contract.", nameof(module));
        if (!Guid.TryParseExact(contract.AssetId, "D", out Guid contractId) || contractId != surface.ContractAssetId)
        {
            throw new ArgumentException(
                $"Surface reference belongs to contract '{surface.ContractAssetId:D}', not module '{module.Name}' contract '{contract.AssetId}'.",
                nameof(surface));
        }

        ShaderSurfaceDescriptor descriptor = contract.FindSurface(surface.SurfaceId)
            ?? throw new ArgumentException(
                $"Shader contract '{contract.Name}' does not declare surface '{surface.SurfaceId:D}'.",
                nameof(surface));
        string familyName = descriptor.Family switch
        {
            ShaderSurfaceFamily.Standard => ShaderLibrary.StandardTemplateName,
            ShaderSurfaceFamily.MToon => ShaderLibrary.MToonTemplateName,
            ShaderSurfaceFamily.Unlit => ShaderLibrary.UnlitTemplateName,
            _ => throw new InvalidOperationException(
                $"Shader surface '{descriptor.Name}' has no supported standard pass family.")
        };
        ShaderAsset family = shaders.FirstOrDefault(shader =>
                string.Equals(shader.Name, familyName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Built-in surface family '{familyName}' is not registered.");

        List<(ShaderPassId Pass, ShaderProgramReference Program, ShaderPassSource Source)> overrides = [];
        HashSet<ShaderSurfacePass> assignedPasses = [];
        foreach (ShaderSurfacePassDescriptor pass in descriptor.Passes)
        {
            if (!Enum.IsDefined(pass.Pass) ||
                !assignedPasses.Add(pass.Pass) ||
                !Guid.TryParseExact(pass.ProgramId, "D", out Guid programId))
            {
                throw new InvalidOperationException(
                    $"Shader surface '{descriptor.Name}' contains an invalid or duplicate pass override.");
            }

            ShaderProgramReference program = new(surface.ContractAssetId, programId);
            ShaderSurfacePassReference reference = new(surface, pass.Pass, program);
            overrides.Add((
                ToShaderPassId(reference.Pass),
                reference.Program,
                ShaderProgramContractResolver.CreatePassSource(module, reference)));
        }

        return new ShaderSurfaceComposition(
            $"{contract.Name}/{descriptor.Name}",
            descriptor,
            family,
            overrides.ToArray());
    }

    public void ApplyTo(ShaderAsset shader)
    {
        ArgumentNullException.ThrowIfNull(shader);
        shader.GraphCompilation = Family.GraphCompilation;
        foreach ((ShaderPassId pass, ShaderProgramReference program, ShaderPassSource source) in _overrides)
        {
            shader.AssignPass(pass, source, program);
        }
    }

    public void RegisterGeneratedSources(GeneratedShaderModule module, InMemoryShaderSourceProvider sources)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(sources);

        string[] logicalPaths = Descriptor.Passes
            .Select(static pass => pass.LogicalPath)
            .Concat(_overrides.Select(static pass => pass.Source.LogicalPath))
            .Append(module.Contract?.LogicalPath)
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(static path => path!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        foreach ((ShaderLanguage language, RhiShaderTarget target) in new[]
                 {
                     (ShaderLanguage.Hlsl, RhiShaderTarget.Hlsl6_6),
                     (ShaderLanguage.Wgsl, RhiShaderTarget.Wgsl)
                 })
        {
            if (module.GetArtifact(language) is not { } artifact)
            {
                continue;
            }

            foreach (string logicalPath in logicalPaths)
            {
                sources.SetSource(ShaderSourcePathResolver.Resolve(logicalPath, target), artifact.Source);
            }
        }
    }

    private static ShaderPassId ToShaderPassId(ShaderSurfacePass pass) => pass switch
    {
        ShaderSurfacePass.ForwardMain => ShaderPassId.ForwardMain,
        ShaderSurfacePass.Transparent => ShaderPassId.Transparent,
        ShaderSurfacePass.ShadowCaster => ShaderPassId.ShadowCaster,
        ShaderSurfacePass.RsmCaster => ShaderPassId.RsmCaster,
        ShaderSurfacePass.MeshletForward => ShaderPassId.MeshletForward,
        ShaderSurfacePass.Outline => ShaderPassId.Outline,
        ShaderSurfacePass.DepthPrePass => ShaderPassId.DepthPrePass,
        _ => throw new ArgumentOutOfRangeException(nameof(pass), pass, "Unknown surface pass.")
    };
}
