using System.Globalization;
using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Switches the <see cref="MaterialRenderProfile"/> of individual scene instances at runtime and restores their exact
/// source material on clear, without reloading content.
/// </summary>
/// <remarks>
/// <para>
/// Each overridden instance receives a private copy of its source <see cref="AibouMaterial"/> that keeps the authored
/// textures, parameters, blend mode, alpha cutoff, culling, and feature overrides, and only changes the shading model,
/// template, and toon controls. Instances that share a material handle, for example two avatars loaded from one model,
/// are therefore isolated from each other, and the shared handle and its cached <see cref="MaterialInstance"/> are never
/// modified.
/// </para>
/// <para>
/// The four toon profiles share one derived material per instance, so switching among them only edits that instance's
/// draw flags and subsurface controls. Switching to <see cref="MaterialRenderProfile.Pbr"/> or
/// <see cref="MaterialRenderProfile.Custom"/> registers a replacement copy and releases the previous one. A derived copy
/// is unpinned and dropped from the <see cref="MaterialRegistry"/> on clear or dispose, after which content budget
/// eviction can reclaim it.
/// </para>
/// <para>
/// Copies are taken when a profile is applied; hot reloading the source material afterward does not update an active
/// override until <see cref="Apply(uint, MaterialRenderProfile, ToonSubsurfaceSettings?, string?)"/> is called again.
/// </para>
/// </remarks>
public sealed class MaterialProfileOverrides : IDisposable
{
    private sealed class Entry
    {
        public required AssetHandle<AibouMaterial> Source;
        public uint SourceVersion;
        public AssetHandle<AibouMaterial> Derived;
        public string DerivedKey = string.Empty;
        public MaterialRenderProfile Profile;
    }

    private const string ToonKey = "toon";
    private const string PbrKey = "pbr";

    private readonly RenderScene _scene;
    private readonly MaterialRegistry _registry;
    private readonly IContentManager _content;
    private readonly Dictionary<uint, Entry> _entries = new();
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="MaterialProfileOverrides"/> class.</summary>
    /// <param name="scene">The scene whose instances are overridden.</param>
    /// <param name="registry">The material registry that resolves derived materials.</param>
    /// <param name="content">The content manager that owns source and derived materials.</param>
    public MaterialProfileOverrides(RenderScene scene, MaterialRegistry registry, IContentManager content)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(content);
        _scene = scene;
        _registry = registry;
        _content = content;
    }

    /// <summary>Gets the number of instances with an active override.</summary>
    public int ActiveCount => _entries.Count;

    /// <summary>
    /// Applies a render profile to one scene instance, replacing any previous override of that instance.
    /// </summary>
    /// <param name="instanceId">The scene instance identifier.</param>
    /// <param name="profile">The profile to apply.</param>
    /// <param name="subsurface">
    /// The subsurface controls of <see cref="MaterialRenderProfile.ToonSubsurface"/> and
    /// <see cref="MaterialRenderProfile.ToonSubsurfaceProfile"/>; <see langword="null"/> keeps the source material's
    /// authored controls, or <see cref="ToonSubsurfaceSettings.Default"/> when it names none.
    /// Later toon-profile calls with <see langword="null"/> keep the instance's current controls.
    /// </param>
    /// <param name="customTemplate">The template name required by <see cref="MaterialRenderProfile.Custom"/>.</param>
    /// <returns>The instance's derived <see cref="MaterialInstance"/>, which can be edited live.</returns>
    /// <exception cref="ArgumentException">The instance or its material does not exist, or the profile is unknown.</exception>
    /// <exception cref="InvalidOperationException">The custom template is not registered.</exception>
    public MaterialInstance Apply(uint instanceId, MaterialRenderProfile profile, ToonSubsurfaceSettings? subsurface = null,
        string? customTemplate = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Enum.IsDefined(profile))
        {
            throw new ArgumentException($"Unknown material render profile {(int)profile}.", nameof(profile));
        }

        string? resolvedCustomTemplate = profile == MaterialRenderProfile.Custom
            ? ValidateCustomTemplate(customTemplate)
            : customTemplate;
        MaterialTemplate? customSurfaceTemplate = profile == MaterialRenderProfile.Custom &&
            _registry.TryGetTemplate(resolvedCustomTemplate!, out MaterialTemplate? resolvedTemplate) &&
            resolvedTemplate?.Surface is not null
                ? resolvedTemplate
                : null;

        string derivedKey = profile switch
        {
            MaterialRenderProfile.Pbr => PbrKey,
            MaterialRenderProfile.Custom => "custom:" + resolvedCustomTemplate,
            _ => ToonKey
        };

        return ApplyCore(instanceId, profile, subsurface, derivedKey, resolvedCustomTemplate, customSurfaceTemplate);
    }

    /// <summary>
    /// Applies a custom material profile by stable generated surface identity.
    /// </summary>
    /// <param name="instanceId">The scene instance identifier.</param>
    /// <param name="profile">Must be <see cref="MaterialRenderProfile.Custom"/>.</param>
    /// <param name="customSurface">The registered generated surface to apply.</param>
    /// <param name="subsurface">Optional toon subsurface controls; not used by custom surfaces.</param>
    /// <returns>The instance's derived <see cref="MaterialInstance"/>, which can be edited live.</returns>
    public MaterialInstance Apply(
        uint instanceId,
        MaterialRenderProfile profile,
        ShaderSurfaceReference customSurface,
        ToonSubsurfaceSettings? subsurface = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (profile != MaterialRenderProfile.Custom)
        {
            throw new ArgumentException(
                "A stable custom surface reference can only be used with MaterialRenderProfile.Custom.",
                nameof(profile));
        }

        if (!_registry.TryGetTemplate(customSurface, out MaterialTemplate? template) || template is null)
        {
            throw new InvalidOperationException(
                $"Custom material surface '{customSurface.SurfaceId:D}' from contract '{customSurface.ContractAssetId:D}' is not registered.");
        }

        string derivedKey = $"surface:{customSurface.ContractAssetId:D}:{customSurface.SurfaceId:D}";
        return ApplyCore(instanceId, profile, subsurface, derivedKey, template.Name, template);
    }

    /// <summary>Applies a custom material profile by stable bounded shader graph asset identity.</summary>
    /// <param name="instanceId">The scene instance identifier.</param>
    /// <param name="profile">Must be <see cref="MaterialRenderProfile.Custom"/>.</param>
    /// <param name="customGraph">The bounded graph asset to apply.</param>
    /// <param name="subsurface">Optional toon subsurface controls; not used by custom graphs.</param>
    /// <returns>The instance's derived <see cref="MaterialInstance"/>, which can be edited live.</returns>
    public MaterialInstance Apply(
        uint instanceId,
        MaterialRenderProfile profile,
        ShaderGraphAsset customGraph,
        ToonSubsurfaceSettings? subsurface = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (profile != MaterialRenderProfile.Custom)
        {
            throw new ArgumentException(
                "A bounded graph asset can only be used with MaterialRenderProfile.Custom.",
                nameof(profile));
        }

        _ = _registry.RegisterGraph(customGraph);
        string derivedKey = $"graph:{customGraph.AssetId}";
        return ApplyCore(instanceId, profile, subsurface, derivedKey, customGraph.AssetId, customSurfaceTemplate: null);
    }

    private MaterialInstance ApplyCore(
        uint instanceId,
        MaterialRenderProfile profile,
        ToonSubsurfaceSettings? subsurface,
        string derivedKey,
        string? customTemplate,
        MaterialTemplate? customSurfaceTemplate)
    {
        if (!_scene.TryGetInstance(instanceId, out RenderInstance renderInstance))
        {
            throw new ArgumentException($"Scene instance {instanceId} does not exist.", nameof(instanceId));
        }

        if (!_entries.TryGetValue(instanceId, out Entry? entry))
        {
            entry = new Entry { Source = renderInstance.Material };
        }

        uint version = _content.GetMaterialVersion(entry.Source);
        if (entry.SourceVersion != version || !string.Equals(entry.DerivedKey, derivedKey, StringComparison.Ordinal))
        {
            bool first = !entry.Derived.IsValid;
            if (!_content.TryGetMaterial(entry.Source, out var source) || source is null ||
                (first && !_content.Retain(entry.Source)))
            {
                throw new ArgumentException($"Scene instance {instanceId} has no resident source material.", nameof(instanceId));
            }

            AssetHandle<AibouMaterial> handle = default;
            try
            {
                AibouMaterial derived = CreateDerived(source, profile, customTemplate, customSurfaceTemplate);
                handle = _content.RegisterMaterial(derived);
                if (!_content.Retain(handle))
                {
                    throw new InvalidOperationException("Could not retain the profile material.");
                }
                _registry.Resolve(handle, derived);
                if (!_scene.SetMaterial(instanceId, handle))
                {
                    throw new ArgumentException($"Scene instance {instanceId} does not exist.", nameof(instanceId));
                }
            }
            catch
            {
                if (handle.IsValid)
                {
                    ReleaseDerived(handle);
                }
                if (first)
                {
                    _content.Release(entry.Source);
                }
                throw;
            }

            if (entry.Derived.IsValid)
            {
                ReleaseDerived(entry.Derived);
            }

            entry.Derived = handle;
            entry.SourceVersion = version;
            entry.DerivedKey = derivedKey;
            _entries[instanceId] = entry;
        }

        entry.Profile = profile;
        MaterialInstance instance = ResolveDerived(entry);
        if (derivedKey == ToonKey)
        {
            ApplyToonProfile(instance, profile, subsurface);
        }

        return instance;
    }

    /// <summary>Restores the exact source material handle of one instance and releases its derived material.</summary>
    /// <param name="instanceId">The scene instance identifier.</param>
    /// <returns><see langword="true"/> if the instance had an override; otherwise <see langword="false"/>.</returns>
    public bool Clear(uint instanceId)
    {
        if (!_entries.Remove(instanceId, out Entry? entry))
        {
            return false;
        }

        _scene.SetMaterial(instanceId, entry.Source);
        _content.Release(entry.Source);
        ReleaseDerived(entry.Derived);
        return true;
    }

    /// <summary>Restores every overridden instance.</summary>
    public void ClearAll()
    {
        foreach (uint id in _entries.Keys.ToArray())
        {
            Clear(id);
        }
    }

    /// <summary>Gets the active profile of an instance.</summary>
    /// <param name="instanceId">The scene instance identifier.</param>
    /// <param name="profile">Receives the profile when an override is active.</param>
    /// <returns><see langword="true"/> if the instance has an override; otherwise <see langword="false"/>.</returns>
    public bool TryGetProfile(uint instanceId, out MaterialRenderProfile profile)
    {
        if (_entries.TryGetValue(instanceId, out Entry? entry))
        {
            profile = entry.Profile;
            return true;
        }

        profile = default;
        return false;
    }

    /// <summary>Gets the source material handle an instance is restored to on clear.</summary>
    /// <param name="instanceId">The scene instance identifier.</param>
    /// <param name="source">Receives the source handle when an override is active.</param>
    /// <returns><see langword="true"/> if the instance has an override; otherwise <see langword="false"/>.</returns>
    public bool TryGetSourceMaterial(uint instanceId, out AssetHandle<AibouMaterial> source)
    {
        if (_entries.TryGetValue(instanceId, out Entry? entry))
        {
            source = entry.Source;
            return true;
        }

        source = AssetHandle<AibouMaterial>.Invalid;
        return false;
    }

    /// <summary>Gets the private material instance of an overridden scene instance for live edits.</summary>
    /// <param name="instanceId">The scene instance identifier.</param>
    /// <param name="instance">Receives the derived material instance when an override is active.</param>
    /// <returns><see langword="true"/> if the instance has an override; otherwise <see langword="false"/>.</returns>
    public bool TryGetMaterialInstance(uint instanceId, out MaterialInstance? instance)
    {
        if (_entries.TryGetValue(instanceId, out Entry? entry))
        {
            instance = ResolveDerived(entry);
            return true;
        }

        instance = null;
        return false;
    }

    /// <summary>Restores every overridden instance and releases all derived materials.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ClearAll();
        _disposed = true;
    }

    private string ValidateCustomTemplate(string? customTemplate)
    {
        if (string.IsNullOrWhiteSpace(customTemplate))
        {
            throw new InvalidOperationException(
                "MaterialRenderProfile.Custom requires a template name. Register it with MaterialRegistry.RegisterTemplate " +
                "or add a shader graph to the ShaderLibrary, then pass its name.");
        }

        if (!_registry.CanResolveTemplate(customTemplate))
        {
            throw new InvalidOperationException(
                $"Custom material template '{customTemplate}' is not registered. Register it with " +
                "MaterialRegistry.RegisterTemplate or add a shader graph with that name to the ShaderLibrary; packaged " +
                "builds must also cook its shader variants (see docs/jam.md).");
        }

        return customTemplate;
    }

    private static AibouMaterial CreateDerived(
        AibouMaterial source,
        MaterialRenderProfile profile,
        string? customTemplate,
        MaterialTemplate? customSurfaceTemplate)
    {
        bool toon = profile is MaterialRenderProfile.MToonUnlit or MaterialRenderProfile.MToonLit
            or MaterialRenderProfile.ToonSubsurface or MaterialRenderProfile.ToonSubsurfaceProfile;
        var derived = new AibouMaterial
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"{source.Name}#{profile}"),
            ShadingModel = profile switch
            {
                MaterialRenderProfile.Pbr => MaterialShadingModel.PbrMetallicRoughness,
                MaterialRenderProfile.Custom => source.ShadingModel,
                _ => MaterialShadingModel.MToon
            },
            ShaderTemplate = profile switch
            {
                MaterialRenderProfile.Pbr => null,
                MaterialRenderProfile.Custom => customTemplate,
                _ => "Aibou/MToon"
            },
            ShaderSurfaceContractId = profile == MaterialRenderProfile.Custom
                ? customSurfaceTemplate?.Surface?.ContractAssetId
                : null,
            ShaderSurfaceId = profile == MaterialRenderProfile.Custom
                ? customSurfaceTemplate?.Surface?.SurfaceId
                : null,
            ShaderSurfaceLayoutVersion = profile == MaterialRenderProfile.Custom
                ? customSurfaceTemplate?.SurfaceLayoutVersion ?? 1
                : 1,
            BlendMode = source.BlendMode,
            CullMode = source.CullMode,
            DoubleSided = source.DoubleSided,
            AlphaCutoff = source.AlphaCutoff,
            FeatureOverrides = source.FeatureOverrides is null ? null : (string[])source.FeatureOverrides.Clone(),
            Scalars = new Dictionary<string, float>(source.Scalars, StringComparer.OrdinalIgnoreCase),
            Vectors = new Dictionary<string, Vector4>(source.Vectors, StringComparer.OrdinalIgnoreCase),
            Textures = new Dictionary<string, AssetHandle<AibouTexture>>(source.Textures, StringComparer.OrdinalIgnoreCase)
        };

        if (!toon)
        {
            // Toon controls only apply to Aibou/MToon; the validator rejects toonLighting elsewhere.
            derived.Scalars.Remove(MaterialParameterNames.ToonLighting);
        }

        return derived;
    }

    private MaterialInstance ResolveDerived(Entry entry)
    {
        if (!_content.TryGetMaterial(entry.Derived, out AibouMaterial? material) || material is null)
        {
            throw new InvalidOperationException($"Derived material {entry.Derived.Id} is no longer resident.");
        }

        return _registry.Resolve(entry.Derived, material);
    }

    private static void ApplyToonProfile(MaterialInstance instance, MaterialRenderProfile profile,
        ToonSubsurfaceSettings? subsurface)
    {
        instance.ToonLighting = profile switch
        {
            MaterialRenderProfile.MToonUnlit => MaterialToonLighting.Unlit,
            MaterialRenderProfile.ToonSubsurface => MaterialToonLighting.Subsurface,
            MaterialRenderProfile.ToonSubsurfaceProfile => MaterialToonLighting.SubsurfaceProfile,
            _ => MaterialToonLighting.Lit
        };

        if (subsurface is { } settings)
        {
            instance.Subsurface = settings;
        }
    }

    private void ReleaseDerived(AssetHandle<AibouMaterial> handle)
    {
        _content.Release(handle);
        _registry.RemoveInstance(handle);
    }
}
