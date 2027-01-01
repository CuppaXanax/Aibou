using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;

namespace Aibou.Shaders.Cooker;

/// <summary>Hardware capabilities represented in a cooked shader-set tier.</summary>
[Flags]
public enum ShaderCapabilityFlags : byte
{
    /// <summary>No optional hardware capability is required.</summary>
    None = 0,
    /// <summary>The tier selects mesh-shader pipelines.</summary>
    MeshShaders = 1 << 0,
    /// <summary>The tier selects ray-tracing shader requests.</summary>
    RayTracing = 1 << 1,
    /// <summary>The tier requires Shader Model 6.6.</summary>
    ShaderModel66 = 1 << 2
}

/// <summary>Declares a renderer pass, target layout and optional material/capability filter.</summary>
public readonly record struct ShaderSetPass(
    ShaderPassId Pass,
    byte TargetLayoutId,
    ShaderCapabilityFlags RequiredCapabilities = ShaderCapabilityFlags.None,
    RHIBlendMode? BlendMode = null);

/// <summary>A named renderer capability tier and the passes/effects enabled in it.</summary>
public sealed class ShaderSetTier
{
    private readonly IReadOnlyList<ShaderSetPass> _passes;

    public string Name { get; }
    public ShaderCapabilityFlags Capabilities { get; }
    public IReadOnlyList<ShaderSetPass> Passes => _passes;

    /// <summary>Initializes a tier; collection order does not affect enumeration.</summary>
    public ShaderSetTier(string name, ShaderCapabilityFlags capabilities, IEnumerable<ShaderSetPass> passes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(passes);
        Name = name;
        Capabilities = capabilities;
        List<ShaderSetPass> declaredPasses = [];
        foreach (ShaderSetPass pass in passes)
        {
            if (declaredPasses.Count == ShaderVariantPlanner.MaximumCandidates)
            {
                throw new InvalidOperationException(
                    $"Shader set pass axis exceeds the finite planner limit of {ShaderVariantPlanner.MaximumCandidates:N0} choices.");
            }

            declaredPasses.Add(pass);
        }
        _passes = Array.AsReadOnly(declaredPasses.ToArray());
    }
}

/// <summary>A material's shader permutation inputs and fixed-function render state.</summary>
public readonly record struct ShaderSetMaterial(
    string Name,
    ShaderAsset Shader,
    ShaderFeatureFlags Features,
    ShadingModelId ShadingModel,
    RenderStateKey State)
{
    /// <summary>Builds a shader-set entry from material content using the renderer's material feature/state rules.</summary>
    public static ShaderSetMaterial FromMaterial(string name, ShaderAsset shader, AibouMaterial material)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(shader);
        MaterialShaderMapping mapping = MaterialShaderMapping.FromMaterial(material, shader);
        return new ShaderSetMaterial(
            name,
            shader,
            mapping.Features,
            mapping.ShadingModel,
            mapping.State);
    }

    /// <summary>Builds a shader-set entry using the selected material template's shading model and shader.</summary>
    public static ShaderSetMaterial FromTemplate(string name, MaterialTemplate template, AibouMaterial material)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        MaterialShaderMapping mapping = MaterialShaderMapping.FromTemplate(material, template);
        return new ShaderSetMaterial(
            name,
            template.Shader,
            mapping.Features,
            mapping.ShadingModel,
            mapping.State);
    }
}

/// <summary>A finite, named quality choice that contributes material shader features.</summary>
public readonly record struct ShaderSetQuality(string Name, ShaderFeatureFlags Features = ShaderFeatureFlags.None);

/// <summary>Adds a pipeline variant needed by a dynamic path not represented by material/pass expansion.</summary>
public sealed record ShaderSetExtraPipelineVariant(
    PipelineVariantKey Key,
    ShaderCapabilityFlags RequiredCapabilities = ShaderCapabilityFlags.None);

/// <summary>Adds a shader stage variant needed by a dynamic path.</summary>
public sealed record ShaderSetExtraShaderVariant(
    ShaderVariantKey Key,
    ShaderCapabilityFlags RequiredCapabilities = ShaderCapabilityFlags.None);

/// <summary>Adds a direct compiler request, such as a compute or ray-tracing stage.</summary>
public sealed record ShaderSetExtraRequest(
    ShaderCompileRequest Request,
    ShaderCapabilityFlags RequiredCapabilities = ShaderCapabilityFlags.None);

/// <summary>Adds a generated shader module entry needed by a dynamic path.</summary>
public sealed record ShaderSetExtraGeneratedShaderEntry(
    GeneratedShaderModule Module,
    string EntryPoint,
    ShaderCapabilityFlags RequiredCapabilities = ShaderCapabilityFlags.None,
    string? RequestName = null,
    IReadOnlyDictionary<string, string>? Defines = null);

/// <summary>
/// Describes all shader assets, finite quality/material choices, render tiers and explicit dynamic extras that a game ships.
/// </summary>
public sealed class ShaderSet
{
    private static readonly ShaderSetMeshMode[] DrawModes =
    [
        new("static", ShaderFeatureFlags.None),
        new("skinned", ShaderFeatureFlags.Skinned),
        new("morph", ShaderFeatureFlags.Morph),
        new("skinned+morph", ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Morph),
        new("pre-skinned", ShaderFeatureFlags.None)
    ];

    private readonly ShaderAsset[] _shaders;
    private readonly ShaderSetMaterial[] _materials;
    private readonly ShaderSetQuality[] _qualities;
    private readonly ShaderSetTier[] _tiers;
    private readonly ShaderSetExtraPipelineVariant[] _extraPipelines;
    private readonly ShaderSetExtraShaderVariant[] _extraShaderVariants;
    private readonly ShaderSetExtraRequest[] _extraRequests;
    private readonly ShaderSetExtraGeneratedShaderEntry[] _extraGeneratedShaderEntries;
    private readonly ShaderCompileRequest[] _builtInRequests;
    private readonly Dictionary<ushort, ShaderAsset> _assetsById;

    /// <summary>Creates a shader set from game assets and renderer configuration.</summary>
    public ShaderSet(
        IEnumerable<ShaderAsset> shaders,
        IEnumerable<ShaderSetMaterial> materials,
        IEnumerable<ShaderSetTier> tiers,
        IEnumerable<ShaderSetExtraPipelineVariant>? extraPipelines = null,
        IEnumerable<ShaderSetExtraShaderVariant>? extraShaderVariants = null,
        IEnumerable<ShaderSetExtraRequest>? extraRequests = null,
        IEnumerable<ShaderSetExtraGeneratedShaderEntry>? extraGeneratedShaderEntries = null,
        IEnumerable<ShaderSetQuality>? qualities = null)
        : this(
            shaders,
            materials,
            tiers,
            extraPipelines,
            extraShaderVariants,
            extraRequests,
            extraGeneratedShaderEntries,
            builtInRequests: null,
            qualities: qualities)
    {
    }

    private ShaderSet(
        IEnumerable<ShaderAsset> shaders,
        IEnumerable<ShaderSetMaterial> materials,
        IEnumerable<ShaderSetTier> tiers,
        IEnumerable<ShaderSetExtraPipelineVariant>? extraPipelines,
        IEnumerable<ShaderSetExtraShaderVariant>? extraShaderVariants,
        IEnumerable<ShaderSetExtraRequest>? extraRequests,
        IEnumerable<ShaderSetExtraGeneratedShaderEntry>? extraGeneratedShaderEntries,
        IEnumerable<ShaderCompileRequest>? builtInRequests,
        IEnumerable<ShaderSetQuality>? qualities)
    {
        ArgumentNullException.ThrowIfNull(shaders);
        ArgumentNullException.ThrowIfNull(materials);
        ArgumentNullException.ThrowIfNull(tiers);

        _shaders = ToBoundedArray(shaders, nameof(shaders));
        _materials = ToBoundedArray(materials, nameof(materials));
        _tiers = ToBoundedArray(tiers, nameof(tiers));
        _qualities = qualities is null
            ? [new ShaderSetQuality("default")]
            : ToBoundedArray(qualities, nameof(qualities));
        _extraPipelines = extraPipelines is null ? [] : ToBoundedArray(extraPipelines, nameof(extraPipelines));
        _extraShaderVariants = extraShaderVariants is null ? [] : ToBoundedArray(extraShaderVariants, nameof(extraShaderVariants));
        _extraRequests = extraRequests is null ? [] : ToBoundedArray(extraRequests, nameof(extraRequests));
        _extraGeneratedShaderEntries = extraGeneratedShaderEntries is null
            ? []
            : ToBoundedArray(extraGeneratedShaderEntries, nameof(extraGeneratedShaderEntries));
        _builtInRequests = builtInRequests is null ? [] : ToBoundedArray(builtInRequests, nameof(builtInRequests));
        if (_tiers.Length == 0)
        {
            throw new ArgumentException("At least one capability tier is required.", nameof(tiers));
        }
        if (_qualities.Length == 0)
        {
            throw new ArgumentException("At least one finite quality choice is required.", nameof(qualities));
        }

        HashSet<string> qualityNames = new(StringComparer.Ordinal);
        foreach (ShaderSetQuality quality in _qualities)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(quality.Name);
            if (!qualityNames.Add(quality.Name))
            {
                throw new ArgumentException($"Duplicate shader-set quality '{quality.Name}'.", nameof(qualities));
            }
        }
        HashSet<string> tierNames = new(StringComparer.Ordinal);
        foreach (ShaderSetTier tier in _tiers)
        {
            ArgumentNullException.ThrowIfNull(tier);
            if (!tierNames.Add(tier.Name))
            {
                throw new ArgumentException($"Duplicate shader-set tier '{tier.Name}'.", nameof(tiers));
            }
        }
        _assetsById = new Dictionary<ushort, ShaderAsset>(_shaders.Length);
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (ShaderAsset shader in _shaders)
        {
            ArgumentNullException.ThrowIfNull(shader);
            if (!_assetsById.TryAdd(shader.Id, shader) || !names.Add(shader.Name))
            {
                throw new ArgumentException($"Shader ids and names must be unique; duplicate '{shader.Name}' ({shader.Id}).", nameof(shaders));
            }
        }
        HashSet<string> materialNames = new(StringComparer.Ordinal);
        foreach (ShaderSetMaterial material in _materials)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(material.Name);
            ArgumentNullException.ThrowIfNull(material.Shader);
            if (!_assetsById.TryGetValue(material.Shader.Id, out ShaderAsset? registered) ||
                !ReferenceEquals(registered, material.Shader))
            {
                throw new ArgumentException($"Material '{material.Name}' references shader '{material.Shader.Name}' that is not in this shader set.", nameof(materials));
            }
            if (!materialNames.Add(material.Name))
            {
                throw new ArgumentException($"Duplicate shader-set material '{material.Name}'.", nameof(materials));
            }
        }
        foreach (ShaderSetExtraGeneratedShaderEntry extra in _extraGeneratedShaderEntries)
        {
            ArgumentNullException.ThrowIfNull(extra);
            ArgumentNullException.ThrowIfNull(extra.Module);
            ArgumentException.ThrowIfNullOrWhiteSpace(extra.EntryPoint);
            if (extra.RequestName is not null)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(extra.RequestName);
            }
            if (extra.Module.FindEntry(extra.EntryPoint) is null)
            {
                throw new ArgumentException(
                    $"Generated shader module '{extra.Module.Name}' has no entry point '{extra.EntryPoint}'.",
                    nameof(extraGeneratedShaderEntries));
            }
        }
    }

    /// <summary>Creates a shader set using renderer-owned pass and built-in request requirements.</summary>
    public static ShaderSet ForRenderer(
        IEnumerable<ShaderAsset> shaders,
        IEnumerable<ShaderSetMaterial> materials,
        RendererOptions options,
        IEnumerable<RendererShaderTier> tiers,
        RHIShaderTarget target,
        IShaderSourceProvider? sourceOverrides = null,
        IShaderSourceProvider? sourceFallback = null,
        IShaderGraphEmitter? graphEmitter = null,
        IEnumerable<ShaderSetExtraPipelineVariant>? extraPipelines = null,
        IEnumerable<ShaderSetExtraShaderVariant>? extraShaderVariants = null,
        IEnumerable<ShaderSetExtraRequest>? extraRequests = null,
        IEnumerable<ShaderSetExtraGeneratedShaderEntry>? extraGeneratedShaderEntries = null,
        IEnumerable<ShaderSetQuality>? qualities = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tiers);
        RendererShaderTier[] tierArray = ToBoundedArray(tiers, nameof(tiers))
            .OrderBy(static tier => tier.Name, StringComparer.Ordinal)
            .ToArray();
        if (tierArray.Length == 0)
        {
            throw new ArgumentException("At least one renderer capability tier is required.", nameof(tiers));
        }

        List<ShaderSetTier> shaderTiers = new(tierArray.Length);
        List<ShaderCompileRequest> builtInRequests = [.. Aibou.Rendering.Shaders.UiOverlayShaders.Requests(target, sourceOverrides, sourceFallback)];
        foreach (RendererShaderTier tier in tierArray)
        {
            RendererShaderRequirements requirements = RendererShaderRequirements.Create(
                options,
                tier,
                target,
                sourceOverrides,
                sourceFallback,
                graphEmitter);
            ShaderCapabilityFlags capabilities =
                (tier.MeshShaders ? ShaderCapabilityFlags.MeshShaders : ShaderCapabilityFlags.None) |
                (tier.RayTracing ? ShaderCapabilityFlags.RayTracing : ShaderCapabilityFlags.None) |
                (tier.ShaderModel66 ? ShaderCapabilityFlags.ShaderModel66 : ShaderCapabilityFlags.None);
            ShaderSetPass[] passes = requirements.MaterialPasses
                .Select(static pass => new ShaderSetPass(pass.Pass, pass.TargetLayoutId, BlendMode: pass.BlendMode))
                .ToArray();
            shaderTiers.Add(new ShaderSetTier(tier.Name, capabilities, passes));
            builtInRequests.AddRange(requirements.BuiltInRequests);
        }

        return new ShaderSet(
            shaders,
            materials,
            shaderTiers,
            extraPipelines,
            extraShaderVariants,
            extraRequests,
            extraGeneratedShaderEntries,
            builtInRequests,
            qualities);
    }

    // Forward shading depends on runtime light and per-instance material data. Include the
    // fallback and every supported specialization even when the author declared just one material.
    private static IEnumerable<ShaderSetMaterial> ForwardVariants(ShaderSetMaterial material)
    {
        yield return material;
        ShaderFeatureFlags supported = material.Shader.SupportedFeatures;
        if (material.ShadingModel == ShadingModelId.Pbr && supported.HasFlag(ShaderFeatureFlags.StandardPbr))
        {
            material = material with { Features = material.Features | ShaderFeatureFlags.StandardPbr };
            yield return material;
        }
        if (material.ShadingModel is ShadingModelId.Pbr or ShadingModelId.MToon &&
            supported.HasFlag(ShaderFeatureFlags.SimplePoints))
        {
            yield return material with { Features = material.Features | ShaderFeatureFlags.SimplePoints };
        }
        if (material.ShadingModel == ShadingModelId.MToon && supported.HasFlag(ShaderFeatureFlags.LitToon))
        {
            material = material with { Features = material.Features | ShaderFeatureFlags.LitToon };
            yield return material;
            if (supported.HasFlag(ShaderFeatureFlags.SimplePoints))
            {
                yield return material with { Features = material.Features | ShaderFeatureFlags.SimplePoints };
            }
        }
    }

    /// <summary>Plans all declared finite quality/material/mesh/pass/hardware combinations.</summary>
    public ShaderVariantPlan PlanPipelineVariants()
    {
        ShaderSetQuality[] qualities = _qualities.OrderBy(static quality => quality.Name, StringComparer.Ordinal).ToArray();
        ShaderSetMaterial[] materials = _materials.SelectMany(ForwardVariants).OrderBy(static material => material.Name, StringComparer.Ordinal).ToArray();
        ShaderSetTier[] tiers = _tiers.OrderBy(static tier => tier.Name, StringComparer.Ordinal).ToArray();
        ShaderSetPass[] passes = tiers
            .SelectMany(static tier => tier.Passes)
            .Distinct()
            .OrderBy(static pass => pass.Pass)
            .ThenBy(static pass => pass.TargetLayoutId)
            .ThenBy(static pass => pass.RequiredCapabilities)
            .ThenBy(static pass => pass.BlendMode)
            .ToArray();

        return ShaderVariantPlanner.Plan(
            qualities,
            materials,
            DrawModes,
            passes,
            tiers,
            static quality => quality.Name,
            static material => material.Name,
            static mesh => mesh.Name,
            static pass => $"{pass.Pass}:{pass.TargetLayoutId}",
            static tier => tier.Name,
            (quality, material, mesh, choice, tier) =>
        {
            if (!tier.Passes.Contains(choice))
            {
                return ShaderVariantPlanCandidate.Exclude(
                    "hardware",
                    $"Tier '{tier.Name}' does not enable pass '{choice.Pass}'.");
            }

            ShaderSetPass pass = choice;
            if (!Supports(tier.Capabilities, pass.RequiredCapabilities))
            {
                return ShaderVariantPlanCandidate.Exclude(
                    "hardware",
                    $"Tier '{tier.Name}' does not support pass '{pass.Pass}' requirements '{pass.RequiredCapabilities}'.");
            }

            ShaderPassSource? passSource = material.Shader.GetPass(pass.Pass);
            if (passSource is null)
            {
                throw new InvalidOperationException(
                    $"Shader '{material.Shader.Name}' has no '{pass.Pass}' pass requested by tier '{tier.Name}' for material '{material.Name}'.");
            }
            if (passSource.PipelineKind == RHIPipelineKind.Compute)
            {
                return ShaderVariantPlanCandidate.Exclude(
                    "pass",
                    $"Pass '{pass.Pass}' is a compute program and is not a standard material pipeline choice.");
            }
            if (pass.Pass == ShaderPassId.MeshletForward &&
                HasUnsupportedMeshletSurfaceHooks(material.Shader))
            {
                return ShaderVariantPlanCandidate.Exclude(
                    "pass",
                    $"MeshletForward is omitted for shader '{material.Shader.Name}' because it has unsupported surface hooks or an evaluator.");
            }
            if (!Supports(tier.Capabilities, ToCapabilities(passSource.RequiredFeatures)))
            {
                return ShaderVariantPlanCandidate.Exclude(
                    "hardware",
                    $"Tier '{tier.Name}' does not support shader pass '{pass.Pass}' requirements '{passSource.RequiredFeatures}'.");
            }
            if (pass.BlendMode is { } blend && material.State.BlendMode != blend)
            {
                return ShaderVariantPlanCandidate.Exclude(
                    "pass",
                    $"Material '{material.Name}' uses blend mode '{material.State.BlendMode}', not required '{blend}'.");
            }
            ShaderFeatureFlags unsupportedQualityFeatures = quality.Features & ~material.Shader.SupportedFeatures;
            if (unsupportedQualityFeatures != ShaderFeatureFlags.None)
            {
                return ShaderVariantPlanCandidate.Exclude(
                    "quality",
                    $"Shader '{material.Shader.Name}' does not support quality features '{unsupportedQualityFeatures}'.");
            }

            ShaderFeatureFlags materialFeatures = pass.Pass == ShaderPassId.Outline
                ? material.Features & ShaderFeatureFlags.AlphaTest
                : material.Features;
            if (pass.Pass is not (ShaderPassId.ForwardMain or ShaderPassId.Transparent))
            {
                materialFeatures &= ~(ShaderFeatureFlags.StandardPbr | ShaderFeatureFlags.SimplePoints | ShaderFeatureFlags.LitToon);
            }
            if (pass.TargetLayoutId == PipelineVariantCache.TargetLayoutGBuffer)
            {
                materialFeatures |= ShaderFeatureFlags.Deferred;
            }
            ShaderPermutationKey permutation = ShaderVariantPlanner.Normalize(
                materialFeatures | quality.Features | mesh.Features,
                material.ShadingModel,
                material.Shader.SupportedFeatures,
                pass.Pass);
            PipelineVariantKey key = new(
                material.Shader.Id,
                pass.Pass,
                pass.TargetLayoutId,
                material.State,
                permutation);
            ShaderStageRequest[] stages = ShaderProgramLinker.ResolveStages(pass.Pass, passSource, in permutation);
            return ShaderVariantPlanCandidate.Include(key, stages);
        });
    }

    /// <summary>Expands the shared plan and explicit dynamic extras into deterministic pipeline keys.</summary>
    public IReadOnlyList<PipelineVariantKey> EnumeratePipelineVariants()
    {
        HashSet<PipelineVariantKey> variants = PlanPipelineVariants().Variants.ToHashSet();
        foreach (PipelineVariantKey extra in DeclaredExtraPipelineVariants)
        {
            variants.Add(extra);
        }

        PipelineVariantKey[] ordered = variants.ToArray();
        Array.Sort(ordered, ComparePipelineVariants);
        return Array.AsReadOnly(ordered);
    }

    internal bool IsDeclared(ShaderCapabilityFlags required) =>
        required == ShaderCapabilityFlags.None ||
        _tiers.Any(tier => Supports(tier.Capabilities, required));

    internal bool TryGetShader(ushort shaderId, out ShaderAsset? shader) =>
        _assetsById.TryGetValue(shaderId, out shader);

    internal ShaderAsset? GetShader(ushort shaderId) =>
        _assetsById.TryGetValue(shaderId, out ShaderAsset? shader) ? shader : null;

    internal IEnumerable<PipelineVariantKey> DeclaredExtraPipelineVariants
    {
        get
        {
            foreach (ShaderSetExtraPipelineVariant extra in _extraPipelines)
            {
                if (!IsDeclared(extra.RequiredCapabilities))
                {
                    continue;
                }

                ValidateShader(extra.Key.ShaderId, "extra pipeline");
                ShaderAsset shader = _assetsById[extra.Key.ShaderId];
                ShaderPassSource? pass = shader.GetPass(extra.Key.Pass);
                if (pass is null)
                {
                    throw new InvalidOperationException(
                        $"Shader '{shader.Name}' does not define pass '{extra.Key.Pass}' requested by an extra pipeline.");
                }
                if (!IsDeclared(extra.RequiredCapabilities | ToCapabilities(pass.RequiredFeatures)))
                {
                    continue;
                }
                ValidateSurfaceHooksForPass(shader, extra.Key.Pass);

                ShaderPermutationKey permutation = ShaderVariantPlanner.Normalize(
                    extra.Key.Permutation.FeatureFlags,
                    extra.Key.Permutation.ShadingModelId,
                    shader.SupportedFeatures,
                    extra.Key.Pass);
                yield return new PipelineVariantKey(
                    extra.Key.ShaderId,
                    extra.Key.Pass,
                    extra.Key.TargetLayoutId,
                    extra.Key.State,
                    permutation);
            }
        }
    }

    internal IEnumerable<ShaderSetExtraShaderVariant> DeclaredExtraShaderVariants
    {
        get
        {
            HashSet<ShaderVariantKey> seen = [];
            foreach (ShaderSetExtraShaderVariant extra in _extraShaderVariants)
            {
                if (!IsDeclared(extra.RequiredCapabilities))
                {
                    continue;
                }

                ValidateShader(extra.Key.ShaderId, "extra shader variant");
                ShaderAsset shader = _assetsById[extra.Key.ShaderId];
                ShaderPassSource? pass = shader.GetPass(extra.Key.Pass);
                if (pass is null)
                {
                    throw new InvalidOperationException(
                        $"Shader '{shader.Name}' does not define pass '{extra.Key.Pass}' requested by an extra shader variant.");
                }
                if (IsDeclared(extra.RequiredCapabilities | ToCapabilities(pass.RequiredFeatures)))
                {
                    ValidateSurfaceHooksForPass(shader, extra.Key.Pass);
                    ShaderPermutationKey permutation = ShaderVariantPlanner.Normalize(
                        extra.Key.Permutation.FeatureFlags,
                        extra.Key.Permutation.ShadingModelId,
                        shader.SupportedFeatures,
                        extra.Key.Pass);
                    ShaderVariantKey key = new(
                        extra.Key.ShaderId,
                        extra.Key.Pass,
                        extra.Key.Stage,
                        permutation);
                    if (seen.Add(key))
                    {
                        yield return extra with { Key = key };
                    }
                }
            }
        }
    }

    internal IEnumerable<ShaderSetExtraRequest> DeclaredExtraRequests =>
        _extraRequests.Where(extra => IsDeclared(extra.RequiredCapabilities));

    internal IEnumerable<ShaderSetExtraGeneratedShaderEntry> DeclaredExtraGeneratedShaderEntries
    {
        get
        {
            foreach (ShaderSetExtraGeneratedShaderEntry extra in _extraGeneratedShaderEntries)
            {
                GeneratedShaderEntry entry = extra.Module.FindEntry(extra.EntryPoint)!;
                for (int remaining = extra.Module.Entries.Count; ; remaining--)
                {
                    ShaderFeature requiredFeatures = extra.Module.Contract is { } contract
                        ? (ShaderFeature)contract.RequiredFeatures | entry.RequiredFeatures
                        : extra.Module.RequiredFeatures;
                    if (IsDeclared(extra.RequiredCapabilities | ToCapabilities(requiredFeatures)))
                    {
                        yield return extra with { EntryPoint = entry.Name };
                    }
                    if (string.IsNullOrEmpty(entry.FallbackEntryId))
                    {
                        break;
                    }
                    if (remaining <= 1)
                    {
                        throw new InvalidOperationException($"Cyclic fallback chain for '{extra.Module.Name}.{extra.EntryPoint}'.");
                    }
                    string nextId = entry.FallbackEntryId;
                    entry = extra.Module.Entries.FirstOrDefault(candidate => candidate.AssetId == nextId)
                        ?? throw new InvalidOperationException($"Missing fallback '{nextId}' for '{extra.Module.Name}.{extra.EntryPoint}'.");
                }
            }
        }
    }

    internal ReadOnlySpan<ShaderCompileRequest> BuiltInRequests => _builtInRequests;

    internal void ValidateShader(ushort shaderId, string source)
    {
        if (!_assetsById.ContainsKey(shaderId))
        {
            throw new InvalidOperationException($"The {source} references ShaderAsset id {shaderId}, which is not declared in the shader set.");
        }
    }

    private int ComparePipelineVariants(PipelineVariantKey left, PipelineVariantKey right)
    {
        int result = StringComparer.Ordinal.Compare(_assetsById[left.ShaderId].Name, _assetsById[right.ShaderId].Name);
        if (result != 0)
        {
            return result;
        }
        result = left.Pass.CompareTo(right.Pass);
        if (result != 0)
        {
            return result;
        }
        result = left.TargetLayoutId.CompareTo(right.TargetLayoutId);
        if (result != 0)
        {
            return result;
        }
        result = left.State.Packed.CompareTo(right.State.Packed);
        if (result != 0)
        {
            return result;
        }
        result = CompareStencil(left.State.ToStencilDesc(), right.State.ToStencilDesc());
        if (result != 0)
        {
            return result;
        }
        result = left.Permutation.Features.CompareTo(right.Permutation.Features);
        return result != 0 ? result : left.Permutation.ShadingModel.CompareTo(right.Permutation.ShadingModel);
    }

    private static int CompareStencil(RHIStencilDesc left, RHIStencilDesc right)
    {
        int result = left.Enabled.CompareTo(right.Enabled);
        if (result != 0)
        {
            return result;
        }
        result = left.ReadMask.CompareTo(right.ReadMask);
        if (result != 0)
        {
            return result;
        }
        result = left.WriteMask.CompareTo(right.WriteMask);
        if (result != 0)
        {
            return result;
        }
        result = left.Compare.CompareTo(right.Compare);
        if (result != 0)
        {
            return result;
        }
        result = left.PassOp.CompareTo(right.PassOp);
        if (result != 0)
        {
            return result;
        }
        result = left.FailOp.CompareTo(right.FailOp);
        return result != 0 ? result : left.DepthFailOp.CompareTo(right.DepthFailOp);
    }

    private static bool Supports(ShaderCapabilityFlags available, ShaderCapabilityFlags required) =>
        (available & required) == required;

    private static bool HasUnsupportedMeshletSurfaceHooks(ShaderAsset shader) =>
        shader.HasEvaluator || shader.MaxDisplacement > 0f || shader.HasCoverage || shader.HasLightEvaluator || shader.HasSurfaceLighting;

    private static void ValidateSurfaceHooksForPass(
        ShaderAsset shader,
        ShaderPassId pass)
    {
        if (pass == ShaderPassId.MeshletForward && HasUnsupportedMeshletSurfaceHooks(shader))
        {
            throw new InvalidOperationException(
                $"Shader '{shader.Name}' has a surface or light evaluator, displacement, or coverage hook, but the MeshletForward pass does not support them.");
        }
    }

    private static T[] ToBoundedArray<T>(IEnumerable<T> source, string axis)
    {
        ArgumentNullException.ThrowIfNull(source);
        List<T> values = [];
        foreach (T value in source)
        {
            if (values.Count == ShaderVariantPlanner.MaximumCandidates)
            {
                throw new InvalidOperationException(
                    $"Shader set '{axis}' axis exceeds the finite planner limit of {ShaderVariantPlanner.MaximumCandidates:N0} choices.");
            }

            values.Add(value);
        }

        return values.ToArray();
    }

    private readonly record struct ShaderSetMeshMode(string Name, ShaderFeatureFlags Features);
    private static ShaderCapabilityFlags ToCapabilities(ShaderFeature features)
    {
        ShaderCapabilityFlags capabilities = ShaderCapabilityFlags.None;
        if ((features & ShaderFeature.MeshShaders) != 0)
        {
            capabilities |= ShaderCapabilityFlags.MeshShaders;
        }
        if ((features & ShaderFeature.RayTracing) != 0)
        {
            capabilities |= ShaderCapabilityFlags.RayTracing;
        }
        if ((features & (ShaderFeature.Int64 | ShaderFeature.BindlessResources)) != 0)
        {
            capabilities |= ShaderCapabilityFlags.ShaderModel66;
        }
        return capabilities;
    }
}
