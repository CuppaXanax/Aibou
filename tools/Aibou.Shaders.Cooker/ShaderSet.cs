using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;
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
    RhiBlendMode? BlendMode = null);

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
        _passes = Array.AsReadOnly(passes.ToArray());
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
/// Describes all shader assets, materials, render tiers and explicit dynamic extras that a game ships.
/// </summary>
public sealed class ShaderSet
{
    private static readonly ShaderFeatureFlags[] DrawFeatureCombinations =
    [
        ShaderFeatureFlags.None,
        ShaderFeatureFlags.Skinned,
        ShaderFeatureFlags.Morph,
        ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Morph
    ];

    private readonly ShaderAsset[] _shaders;
    private readonly ShaderSetMaterial[] _materials;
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
        IEnumerable<ShaderSetExtraGeneratedShaderEntry>? extraGeneratedShaderEntries = null)
        : this(
            shaders,
            materials,
            tiers,
            extraPipelines,
            extraShaderVariants,
            extraRequests,
            extraGeneratedShaderEntries,
            builtInRequests: null)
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
        IEnumerable<ShaderCompileRequest>? builtInRequests)
    {
        ArgumentNullException.ThrowIfNull(shaders);
        ArgumentNullException.ThrowIfNull(materials);
        ArgumentNullException.ThrowIfNull(tiers);

        _shaders = shaders.ToArray();
        _materials = materials.ToArray();
        _tiers = tiers.ToArray();
        _extraPipelines = extraPipelines?.ToArray() ?? [];
        _extraShaderVariants = extraShaderVariants?.ToArray() ?? [];
        _extraRequests = extraRequests?.ToArray() ?? [];
        _extraGeneratedShaderEntries = extraGeneratedShaderEntries?.ToArray() ?? [];
        _builtInRequests = builtInRequests?.ToArray() ?? [];
        if (_tiers.Length == 0)
        {
            throw new ArgumentException("At least one capability tier is required.", nameof(tiers));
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
        RhiShaderTarget target,
        IShaderSourceProvider? sourceOverrides = null,
        IShaderSourceProvider? sourceFallback = null,
        IShaderGraphEmitter? graphEmitter = null,
        IEnumerable<ShaderSetExtraPipelineVariant>? extraPipelines = null,
        IEnumerable<ShaderSetExtraShaderVariant>? extraShaderVariants = null,
        IEnumerable<ShaderSetExtraRequest>? extraRequests = null,
        IEnumerable<ShaderSetExtraGeneratedShaderEntry>? extraGeneratedShaderEntries = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tiers);
        RendererShaderTier[] tierArray = tiers.OrderBy(static tier => tier.Name, StringComparer.Ordinal).ToArray();
        if (tierArray.Length == 0)
        {
            throw new ArgumentException("At least one renderer capability tier is required.", nameof(tiers));
        }

        List<ShaderSetTier> shaderTiers = new(tierArray.Length);
        List<ShaderCompileRequest> builtInRequests = [];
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
            builtInRequests);
    }

    /// <summary>Expands all declared material/pass/tier combinations into deterministic pipeline keys.</summary>
    public IReadOnlyList<PipelineVariantKey> EnumeratePipelineVariants()
    {
        HashSet<PipelineVariantKey> variants = [];
        foreach (ShaderSetTier tier in _tiers.OrderBy(static tier => tier.Name, StringComparer.Ordinal))
        {
            foreach (ShaderSetPass pass in tier.Passes
                         .OrderBy(static pass => pass.Pass)
                         .ThenBy(static pass => pass.TargetLayoutId)
                         .ThenBy(static pass => pass.RequiredCapabilities)
                         .ThenBy(static pass => pass.BlendMode))
            {
                if (!Supports(tier.Capabilities, pass.RequiredCapabilities))
                {
                    continue;
                }
                foreach (ShaderSetMaterial material in _materials.OrderBy(static material => material.Name, StringComparer.Ordinal))
                {
                    ShaderPassSource? passSource = material.Shader.GetPass(pass.Pass);
                    if (passSource is null)
                    {
                        throw new InvalidOperationException(
                            $"Shader '{material.Shader.Name}' has no '{pass.Pass}' pass requested by tier '{tier.Name}' for material '{material.Name}'.");
                    }
                    if (!Supports(tier.Capabilities, ToCapabilities(passSource.RequiredFeatures)))
                    {
                        continue;
                    }
                    if (pass.BlendMode is { } blend && material.State.BlendMode != blend)
                    {
                        continue;
                    }
                    ShaderFeatureFlags materialFeatures = pass.Pass == ShaderPassId.Outline
                        ? material.Features & ShaderFeatureFlags.AlphaTest
                        : material.Features;
                    foreach (ShaderFeatureFlags drawFeatures in DrawFeatureCombinations)
                    {
                        ShaderPermutationKey permutation = ShaderPermutationKey.Normalize(
                            materialFeatures | drawFeatures,
                            material.ShadingModel,
                            material.Shader.SupportedFeatures,
                            pass.Pass);
                        variants.Add(new PipelineVariantKey(
                            material.Shader.Id,
                            pass.Pass,
                            pass.TargetLayoutId,
                            material.State,
                            permutation));
                    }
                }
            }
        }

        foreach (ShaderSetExtraPipelineVariant extra in _extraPipelines)
        {
            if (IsDeclared(extra.RequiredCapabilities))
            {
                ValidateShader(extra.Key.ShaderId, "extra pipeline");
                ShaderAsset shader = _assetsById[extra.Key.ShaderId];
                ShaderPassSource? pass = shader.GetPass(extra.Key.Pass);
                if (pass is null)
                {
                    throw new InvalidOperationException(
                        $"Shader '{shader.Name}' does not define pass '{extra.Key.Pass}' requested by an extra pipeline.");
                }
                if (IsDeclared(extra.RequiredCapabilities | ToCapabilities(pass.RequiredFeatures)))
                {
                    variants.Add(extra.Key);
                }
            }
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

    internal IEnumerable<ShaderSetExtraShaderVariant> DeclaredExtraShaderVariants
    {
        get
        {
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
                    yield return extra;
                }
            }
        }
    }

    internal IEnumerable<ShaderSetExtraRequest> DeclaredExtraRequests =>
        _extraRequests.Where(extra => IsDeclared(extra.RequiredCapabilities));

    internal IEnumerable<ShaderSetExtraGeneratedShaderEntry> DeclaredExtraGeneratedShaderEntries =>
        _extraGeneratedShaderEntries.Where(extra =>
            IsDeclared(extra.RequiredCapabilities | ToCapabilities(
                extra.Module.RequiredFeatures | extra.Module.FindEntry(extra.EntryPoint)!.RequiredFeatures)));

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

    private static int CompareStencil(RhiStencilDesc left, RhiStencilDesc right)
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
