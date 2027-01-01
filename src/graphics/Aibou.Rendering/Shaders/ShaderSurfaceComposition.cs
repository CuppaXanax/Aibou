using System.Collections.ObjectModel;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Shaders.Generated;

namespace Aibou.Rendering.Shaders;

internal sealed class ShaderSurfaceComposition
{
    private readonly (ShaderPassId Pass, ShaderProgramReference Program, ShaderPassSource Source)[] _overrides;

    private ShaderSurfaceComposition(
        string name,
        ShaderSurfaceReference surface,
        ShaderSurfaceDescriptor descriptor,
        ShaderAsset family,
        string surfacePath,
        string? surfaceModulePath,
        string? hlslSurfaceModule,
        string? wgslSurfaceModule,
        (ShaderPassId Pass, ShaderProgramReference Program, ShaderPassSource Source)[] overrides)
    {
        Name = name;
        Surface = surface;
        Descriptor = descriptor;
        Resources = Array.Empty<ShaderResourceDescriptor>();
        ProgramEntryIds = Array.Empty<string>();
        Family = family;
        SurfacePath = surfacePath;
        SurfaceModulePath = surfaceModulePath;
        HlslSurfaceModule = hlslSurfaceModule;
        WgslSurfaceModule = wgslSurfaceModule;
        _overrides = overrides;
    }

    public string Name { get; }
    public ShaderSurfaceReference Surface { get; }
    public ShaderSurfaceDescriptor Descriptor { get; }
    public IReadOnlyList<ShaderResourceDescriptor> Resources { get; private init; }
    public IReadOnlyList<string> ProgramEntryIds { get; private init; }
    public ShaderAsset Family { get; }
    private ShaderGraphCompilation? EvaluatedGraph { get; init; }
    public string SurfacePath { get; }
    public string? SurfaceModulePath { get; }
    private string? HlslSurfaceModule { get; }
    private string? WgslSurfaceModule { get; }

    public static ShaderSurfaceComposition Resolve(
        ShaderSurfaceReference surface,
        GeneratedShaderModule module,
        IEnumerable<ShaderAsset> shaders,
        IShaderGraphEmitter? emitter)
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
            Aibou.Shaders.ShaderSurfaceFamily.Standard => ShaderLibrary.StandardTemplateName,
            Aibou.Shaders.ShaderSurfaceFamily.MToon => ShaderLibrary.MToonTemplateName,
            Aibou.Shaders.ShaderSurfaceFamily.Unlit => ShaderLibrary.UnlitTemplateName,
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

        string surfacePath = family.SurfacePath
            ?? throw new InvalidOperationException($"Built-in surface family '{family.Name}' has no surface path.");
        bool hasSurfaceHooks = descriptor.MaxDisplacement > 0.0f || descriptor.HasCoverage;
        bool requiresSurfaceModule = hasSurfaceHooks || descriptor.HasLightEvaluator || descriptor.HasSurfaceLighting;
        ShaderGraph? standardGraph = family.Graph;
        if ((descriptor.HasEvaluator || requiresSurfaceModule) &&
            (descriptor.Family != Aibou.Shaders.ShaderSurfaceFamily.Standard || descriptor.Passes.Count != 0))
        {
            throw new InvalidOperationException(
                $"Surface '{descriptor.Name}' evaluators and hooks require an unmodified Standard pass family.");
        }

        ShaderGraphCompilation? evaluated = null;
        string? surfaceModulePath = null;
        string? hlslSurfaceModule = null;
        string? wgslSurfaceModule = null;
        if (requiresSurfaceModule)
        {
            GeneratedShaderArtifact? hlslArtifact = module.GetArtifact(ShaderLanguage.Hlsl);
            GeneratedShaderArtifact? wgslArtifact = module.GetArtifact(ShaderLanguage.Wgsl);
            if (hlslArtifact is null || wgslArtifact is null ||
                string.IsNullOrWhiteSpace(hlslArtifact.Source) || string.IsNullOrWhiteSpace(wgslArtifact.Source))
            {
                throw new InvalidOperationException(
                    $"Surface '{descriptor.Name}' requires non-empty HLSL and WGSL generated module artifacts for its hooks.");
            }

            surfaceModulePath = $"Generated/SurfaceModule_{surface.ContractAssetId:N}_{surface.SurfaceId:N}";
            hlslSurfaceModule = hlslArtifact.Source;
            wgslSurfaceModule = wgslArtifact.Source;
        }

        if (descriptor.HasEvaluator || descriptor.HasLightEvaluator || descriptor.HasSurfaceLighting)
        {
            if (emitter is null || standardGraph is null || descriptor.Family != Aibou.Shaders.ShaderSurfaceFamily.Standard ||
                descriptor.Passes.Count != 0 || standardGraph.HasCustomLighting)
            {
                throw new InvalidOperationException($"Surface '{descriptor.Name}' needs an unmodified Standard PBR graph and a backend emitter.");
            }
        }

        if (descriptor.HasEvaluator)
        {
            IShaderGraphEmitter evaluatorEmitter = emitter
                ?? throw new InvalidOperationException($"Surface '{descriptor.Name}' needs a backend emitter.");
            ShaderGraph evaluatorGraph = standardGraph
                ?? throw new InvalidOperationException($"Surface '{descriptor.Name}' needs an unmodified Standard PBR graph.");
            ShaderLanguage language = evaluatorEmitter.Language switch
            {
                ShaderTargetLanguage.Hlsl => ShaderLanguage.Hlsl,
                ShaderTargetLanguage.Wgsl => ShaderLanguage.Wgsl,
                _ => throw new InvalidOperationException($"Surface '{descriptor.Name}' uses an unsupported graph-emitter language.")
            };
            string? source = module.GetArtifact(language)?.Source;
            if (string.IsNullOrWhiteSpace(source))
            {
                throw new InvalidOperationException($"Surface '{descriptor.Name}' has no {language} evaluator artifact.");
            }

            evaluated = ShaderGraphCompiler.CompileWithEvaluator(
                evaluatorGraph,
                evaluatorEmitter,
                source,
                embedEvaluatorSource: !requiresSurfaceModule,
                surfaceLighting: descriptor.HasSurfaceLighting);
            surfacePath = $"Generated/Evaluator_{surface.ContractAssetId:N}_{surface.SurfaceId:N}";
        }

        return new ShaderSurfaceComposition(
            $"{contract.Name}/{descriptor.Name}",
            surface,
            descriptor,
            family,
            surfacePath,
            surfaceModulePath,
            hlslSurfaceModule,
            wgslSurfaceModule,
            overrides.ToArray())
        {
            EvaluatedGraph = evaluated,
            Resources = ResolveSurfaceResources(contract, descriptor),
            ProgramEntryIds = ResolveSurfaceProgramEntryIds(contract, descriptor)
        };
    }

    public void ApplyTo(ShaderAsset shader, GeneratedShaderModule module)
    {
        ArgumentNullException.ThrowIfNull(shader);
        ArgumentNullException.ThrowIfNull(module);
        shader.GraphCompilation = EvaluatedGraph ?? Family.GraphCompilation;
        shader.ConfigureSurfaceModule(
            SurfaceModulePath,
            HlslSurfaceModule,
            WgslSurfaceModule,
            Descriptor.MaxDisplacement,
            Descriptor.HasCoverage,
            Descriptor.HasEvaluator,
            Descriptor.HasLightEvaluator,
            Descriptor.HasSurfaceLighting);
        foreach ((ShaderPassId pass, ShaderProgramReference program, ShaderPassSource source) in _overrides)
        {
            shader.AssignPass(pass, source, program);
        }

        string[] providerNames = GetSurfaceProviderNames(Descriptor);
        string[] sourcePaths = BuildGeneratedSources(module)
            .Select(static source => EmbeddedShaderSourceProvider.NormalizePath(source.Path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        shader.SetSurfaceContract(
            Surface,
            Descriptor,
            Resources,
            Array.AsReadOnly(providerNames),
            sourcePaths,
            ProgramEntryIds.ToArray());
    }

    public void RegisterGeneratedSources(
        GeneratedShaderModule module,
        InMemoryShaderSourceProvider sources,
        IShaderSourceProvider? existingSources = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(sources);

        IReadOnlyList<(string Path, string Source)> generatedSources = BuildGeneratedSources(module);
        ValidateGeneratedSources(generatedSources, existingSources ?? sources);
        foreach ((string path, string source) in generatedSources)
        {
            sources.SetSource(path, source);
        }
    }

    public void ValidateGeneratedSources(GeneratedShaderModule module, IShaderSourceProvider sources)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(sources);

        ValidateGeneratedSources(BuildGeneratedSources(module), sources);
    }

    internal void ValidateGeneratedSources(
        GeneratedShaderModule module,
        IShaderSourceProvider sources,
        IReadOnlySet<string> replaceablePaths,
        InMemoryShaderSourceProvider ownedSources)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(replaceablePaths);
        ArgumentNullException.ThrowIfNull(ownedSources);

        foreach ((string path, string source) in BuildGeneratedSources(module))
        {
            if (sources.TryReadSource(path, out string existing) &&
                !string.Equals(existing, source, StringComparison.Ordinal) &&
                !(replaceablePaths.Contains(EmbeddedShaderSourceProvider.NormalizePath(path)) &&
                  ownedSources.TryReadSource(path, out _)))
            {
                throw new InvalidOperationException($"Generated shader source conflicts with an existing source at '{path}'.");
            }
        }
    }

    internal string[] GetGeneratedSourcePaths(GeneratedShaderModule module) =>
        BuildGeneratedSources(module)
            .Select(static source => EmbeddedShaderSourceProvider.NormalizePath(source.Path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    internal IReadOnlyList<(string Path, string Source)> GetGeneratedSources(GeneratedShaderModule module) =>
        BuildGeneratedSources(module);

    private (string Path, string Source)[] BuildGeneratedSources(GeneratedShaderModule module)
    {
        Dictionary<string, string> generatedSources = new(StringComparer.OrdinalIgnoreCase);
        if (EvaluatedGraph is { } graph)
        {
            bool wgsl = graph.Wgsl.Length != 0;
            string source = wgsl ? graph.Wgsl : graph.Hlsl;
            generatedSources[ShaderLibrary.ResolveSurfacePath(SurfacePath, wgsl)] = source;
        }
        else
        {
            string[] logicalPaths = Descriptor.Passes
                .Select(static pass => pass.LogicalPath)
                .Concat(_overrides.Select(static pass => pass.Source.LogicalPath))
                .Append(module.Contract?.LogicalPath)
                .Where(static path => !string.IsNullOrWhiteSpace(path))
                .Select(static path => path!)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            foreach ((ShaderLanguage language, RHIShaderTarget target) in new[]
                     {
                         (ShaderLanguage.Hlsl, RHIShaderTarget.Hlsl6_6),
                         (ShaderLanguage.Wgsl, RHIShaderTarget.Wgsl)
                     })
            {
                if (module.GetArtifact(language) is not { } artifact)
                {
                    continue;
                }

                foreach (string logicalPath in logicalPaths)
                {
                    string path = ShaderSourcePathResolver.Resolve(logicalPath, target);
                    AddGeneratedSource(generatedSources, path, artifact.Source);

                }
            }
        }

        if (SurfaceModulePath is not null)
        {
            if (HlslSurfaceModule is not null)
            {
                AddGeneratedSource(
                    generatedSources,
                    ShaderLibrary.ResolveSurfacePath(SurfaceModulePath, wgsl: false),
                    HlslSurfaceModule);
            }

            if (WgslSurfaceModule is not null)
            {
                AddGeneratedSource(
                    generatedSources,
                    ShaderLibrary.ResolveSurfacePath(SurfaceModulePath, wgsl: true),
                    WgslSurfaceModule);
            }
        }

        return generatedSources.Select(static pair => (Path: pair.Key, Source: pair.Value)).ToArray();
    }

    private static void AddGeneratedSource(Dictionary<string, string> generatedSources, string path, string source)
    {
        if (generatedSources.TryGetValue(path, out string? existing) &&
            !string.Equals(existing, source, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Generated shader sources conflict at '{path}'.");
        }

        generatedSources[path] = source;
    }

    private static string[] GetSurfaceProviderNames(ShaderSurfaceDescriptor descriptor)
    {
        List<string> names = [];
        if (descriptor.HasEvaluator)
        {
            names.Add("Evaluate");
        }

        if (descriptor.MaxDisplacement > 0.0f)
        {
            names.Add("Displace");
        }

        if (descriptor.HasCoverage)
        {
            names.Add("Coverage");
        }

        if (descriptor.HasSurfaceLighting)
        {
            names.Add("Light");
        }

        if (descriptor.HasLightEvaluator)
        {
            names.Add("EvaluateLight");
        }

        return names.ToArray();
    }

    private static ReadOnlyCollection<ShaderResourceDescriptor> ResolveSurfaceResources(
        ShaderContract contract,
        ShaderSurfaceDescriptor descriptor)
    {
        HashSet<string> resourceIds = new(StringComparer.Ordinal);
        HashSet<string> programIds = new(descriptor.ProgramIds, StringComparer.Ordinal);
        foreach (ShaderSurfacePassDescriptor pass in descriptor.Passes)
        {
            programIds.Add(pass.ProgramId);
        }

        foreach (string programId in programIds)
        {
            ShaderProgramDescriptor? program = contract.FindProgram(programId);
            if (program is null)
            {
                continue;
            }

            foreach (string entryId in program.EntryIds)
            {
                ShaderContractEntry? entry = contract.FindEntry(entryId);
                if (entry is null)
                {
                    continue;
                }

                foreach (string resourceId in entry.ResourceIds)
                {
                    resourceIds.Add(resourceId);
                }
            }
        }

        ShaderResourceDescriptor[] resources = contract.Resources
            .Where(resource => resourceIds.Contains(resource.AssetId))
            .ToArray();
        return Array.AsReadOnly(resources);
    }

    private static ReadOnlyCollection<string> ResolveSurfaceProgramEntryIds(
        ShaderContract contract,
        ShaderSurfaceDescriptor descriptor)
    {
        HashSet<string> programIds = new(descriptor.ProgramIds, StringComparer.Ordinal);
        foreach (ShaderSurfacePassDescriptor pass in descriptor.Passes)
        {
            programIds.Add(pass.ProgramId);
        }

        HashSet<string> entryIds = new(StringComparer.Ordinal);
        foreach (string programId in programIds)
        {
            if (contract.FindProgram(programId) is not { } program)
            {
                continue;
            }

            foreach (string entryId in program.EntryIds)
            {
                entryIds.Add(entryId);
            }
        }

        string[] orderedEntryIds = entryIds.OrderBy(static entryId => entryId, StringComparer.Ordinal).ToArray();
        return Array.AsReadOnly(orderedEntryIds);
    }

    private static void ValidateGeneratedSources(
        IReadOnlyList<(string Path, string Source)> generatedSources,
        IShaderSourceProvider sources)
    {
        foreach ((string path, string source) in generatedSources)
        {
            if (sources.TryReadSource(path, out string existing) &&
                !string.Equals(existing, source, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Generated shader source conflicts with an existing source at '{path}'.");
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
