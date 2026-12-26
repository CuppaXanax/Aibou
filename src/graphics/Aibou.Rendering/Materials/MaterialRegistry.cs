using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Reload;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Materials;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Manages registered <see cref="MaterialTemplate"/> definitions and lazily resolves <see cref="AibouMaterial"/> content assets into render-side <see cref="MaterialInstance"/> objects.
/// </summary>
public sealed partial class MaterialRegistry : IShaderSurfaceResolver
{
    private struct CachedInstance
    {
        public MaterialInstance Instance;
        public uint ContentVersion;
    }

    private readonly ShaderLibrary _shaderLibrary;
    private readonly IContentManager? _content;
    private readonly Dictionary<string, MaterialTemplate> _templates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ShaderSurfaceReference, MaterialTemplate> _surfaceTemplates = new();
    private readonly Dictionary<string, MaterialTemplate> _graphTemplates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ShaderGraphAsset> _graphAssets = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, CachedInstance> _instances = new();

    /// <summary>
    /// Initializes a new <see cref="MaterialRegistry"/> pre-populated with built-in templates (<c>Aibou/Standard</c>, <c>Aibou/MToon</c>, <c>Aibou/Unlit</c>).
    /// </summary>
    /// <param name="shaderLibrary">The shader library providing backing <see cref="ShaderAsset"/> instances.</param>
    public MaterialRegistry(ShaderLibrary shaderLibrary)
        : this(shaderLibrary, content: null)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="MaterialRegistry"/> pre-populated with built-in templates and connected to an <see cref="IContentManager"/> for hot-reload version tracking.
    /// </summary>
    /// <param name="shaderLibrary">The shader library providing backing <see cref="ShaderAsset"/> instances.</param>
    /// <param name="content">The optional content manager queried for material content versions.</param>
    public MaterialRegistry(ShaderLibrary shaderLibrary, IContentManager? content)
    {
        ArgumentNullException.ThrowIfNull(shaderLibrary);
        _shaderLibrary = shaderLibrary;
        _content = content;

        RegisterBuiltInTemplates();
    }

    private void RegisterBuiltInTemplates()
    {
        RegisterTemplate(new MaterialTemplate(
            ShaderLibrary.StandardTemplateName,
            _shaderLibrary.FindByName(ShaderLibrary.StandardTemplateName)!,
            ShadingModelId.Pbr));

        RegisterTemplate(new MaterialTemplate(
            ShaderLibrary.MToonTemplateName,
            _shaderLibrary.FindByName(ShaderLibrary.MToonTemplateName)!,
            ShadingModelId.MToon));

        RegisterTemplate(new MaterialTemplate(
            ShaderLibrary.UnlitTemplateName,
            _shaderLibrary.FindByName(ShaderLibrary.UnlitTemplateName)!,
            ShadingModelId.Unlit));
    }

    /// <summary>
    /// Registers or replaces a material template by name.
    /// </summary>
    /// <param name="template">The template to register.</param>
    public void RegisterTemplate(MaterialTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        _templates[template.Name] = template;
    }

    /// <summary>
    /// Registers a generated surface by stable identity, inheriting its declared built-in pass family and applying
    /// only the typed pass overrides present in its shader contract.
    /// </summary>
    /// <param name="surface">The stable generated surface reference.</param>
    /// <param name="module">The generated module containing the surface contract and override programs.</param>
    /// <returns>The registered material template.</returns>
    public MaterialTemplate RegisterSurface(ShaderSurfaceReference surface, GeneratedShaderModule module)
    {
        if (_surfaceTemplates.TryGetValue(surface, out MaterialTemplate? existing))
        {
            ShaderSurfaceComposition existingComposition = ShaderSurfaceComposition.Resolve(
                surface,
                module,
                _shaderLibrary.AllAssets,
                _shaderLibrary.GraphEmitter);
            existingComposition.ValidateGeneratedSources(module, _shaderLibrary.SourceProvider);
            return existing;
        }

        ShaderSurfaceComposition composition = ShaderSurfaceComposition.Resolve(
            surface,
            module,
            _shaderLibrary.AllAssets,
            _shaderLibrary.GraphEmitter);
        if (_templates.ContainsKey(composition.Name) || _shaderLibrary.FindByName(composition.Name) is not null)
        {
            throw new InvalidOperationException(
                $"Shader surface template '{composition.Name}' is already registered. Surface names must be unique within the material catalog.");
        }

        composition.ValidateGeneratedSources(module, _shaderLibrary.SourceProvider);
        ShaderAsset shader = _shaderLibrary.RegisterSurfaceShader(
            composition.Name,
            composition.SurfacePath,
            composition.Family.DefaultShadingModel,
            composition.Family.SupportedFeatures);
        composition.ApplyTo(shader, module);
        composition.RegisterGeneratedSources(module, _shaderLibrary.InMemorySources, _shaderLibrary.SourceProvider);

        _surfaceTemplates.Add(surface, new MaterialTemplate(composition.Name, shader, composition.Family.DefaultShadingModel));
        MaterialTemplate template;
        try
        {
            template = MaterialTemplate.From(surface, this);
        }
        catch
        {
            _surfaceTemplates.Remove(surface);
            throw;
        }
        _templates.Add(template.Name, template);
        _surfaceTemplates[surface] = template;
        return template;
    }

    /// <summary>
    /// Registers a bounded graph asset and resolves materials by its stable asset ID as well as its display name.
    /// </summary>
    /// <param name="asset">The serialized, bounded shader graph asset.</param>
    /// <param name="defaultShadingModel">The lighting model applied to the graph surface.</param>
    /// <param name="supportedFeatures">The shader features supported by the graph surface.</param>
    /// <returns>The registered material template.</returns>
    public MaterialTemplate RegisterGraph(
        ShaderGraphAsset asset,
        ShadingModelId defaultShadingModel = ShadingModelId.Pbr,
        ShaderFeatureFlags? supportedFeatures = null)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (_graphAssets.TryGetValue(asset.AssetId, out ShaderGraphAsset? previous))
        {
            if (previous.Graph.ContentHash != asset.Graph.ContentHash ||
                !previous.Dependencies.SequenceEqual(asset.Dependencies))
            {
                throw new InvalidOperationException(
                    $"Shader graph asset ID '{asset.AssetId}' is already registered with different graph content or dependencies.");
            }

            return _graphTemplates[asset.AssetId];
        }

        if (_templates.TryGetValue(asset.AssetId, out MaterialTemplate? idCollision) &&
            !string.Equals(idCollision.Name, asset.Graph.Name, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Shader graph asset ID '{asset.AssetId}' conflicts with registered material template '{idCollision.Name}'.");
        }

        if (_templates.TryGetValue(asset.Graph.Name, out MaterialTemplate? namedTemplate) &&
            namedTemplate.Shader.Graph?.ContentHash != asset.Graph.ContentHash)
        {
            throw new InvalidOperationException(
                $"Shader graph name '{asset.Graph.Name}' conflicts with a registered material template.");
        }

        ShaderAsset shader = _shaderLibrary.RegisterShaderGraph(asset, defaultShadingModel, supportedFeatures);
        MaterialTemplate template = namedTemplate is not null && ReferenceEquals(namedTemplate.Shader, shader)
            ? namedTemplate
            : new MaterialTemplate(asset.Graph.Name, shader, shader.DefaultShadingModel);
        _templates[template.Name] = template;
        _graphAssets.Add(asset.AssetId, asset);
        _graphTemplates.Add(asset.AssetId, template);
        return template;
    }

    /// <summary>
    /// Attempts to look up a registered material template by name.
    /// </summary>
    /// <param name="name">The template name.</param>
    /// <param name="template">Receives the template when found.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    public bool TryGetTemplate(string name, out MaterialTemplate? template) =>
        _graphTemplates.TryGetValue(name, out template) || _templates.TryGetValue(name, out template);

    /// <summary>Attempts to look up a registered material template by stable generated surface identity.</summary>
    /// <param name="surface">The generated surface reference.</param>
    /// <param name="template">Receives the template when found.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    public bool TryGetTemplate(ShaderSurfaceReference surface, out MaterialTemplate? template) =>
        _surfaceTemplates.TryGetValue(surface, out template);

    /// <summary>Attempts to look up a registered graph template by stable asset ID.</summary>
    /// <param name="assetId">The stable graph asset ID.</param>
    /// <param name="template">Receives the template when found.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    public bool TryGetGraphTemplate(string assetId, out MaterialTemplate? template) =>
        _graphTemplates.TryGetValue(assetId, out template);

    /// <inheritdoc />
    public ShaderAsset ResolveSurface(ShaderSurfaceReference surface) =>
        _surfaceTemplates.TryGetValue(surface, out MaterialTemplate? template)
            ? template.Shader
            : throw new InvalidOperationException(
                $"Shader surface '{surface.SurfaceId:D}' from contract '{surface.ContractAssetId:D}' is not registered.");

    /// <summary>
    /// Associates an explicit <see cref="MaterialInstance"/> with a content material handle.
    /// </summary>
    /// <param name="handle">The content material handle.</param>
    /// <param name="instance">The material instance.</param>
    public void RegisterInstance(AssetHandle<AibouMaterial> handle, MaterialInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        uint contentVersion = HotReloadFeature.IsSupported && _content is not null
            ? _content.GetMaterialVersion(handle)
            : 1u;
        if (contentVersion == 0u)
        {
            contentVersion = 1u;
        }

        _instances[handle.Id] = new CachedInstance { Instance = instance, ContentVersion = contentVersion };
    }

    /// <summary>
    /// Attempts to retrieve an already-resolved <see cref="MaterialInstance"/> for a content material handle.
    /// </summary>
    /// <param name="handle">The content material handle.</param>
    /// <param name="instance">Receives the material instance when present.</param>
    /// <returns><see langword="true"/> if resolved; otherwise <see langword="false"/>.</returns>
    public bool TryGetInstance(AssetHandle<AibouMaterial> handle, out MaterialInstance? instance)
    {
        if (_instances.TryGetValue(handle.Id, out var cached))
        {
            instance = cached.Instance;
            return true;
        }
        instance = null;
        return false;
    }

    /// <summary>
    /// Resolves a content-side <see cref="AibouMaterial"/> into a cached render-side <see cref="MaterialInstance"/>,
    /// updating the instance in place when the material's content version advances.
    /// </summary>
    /// <param name="handle">The material asset handle.</param>
    /// <param name="material">The CPU material asset.</param>
    /// <returns>The resolved <see cref="MaterialInstance"/>.</returns>
    public MaterialInstance Resolve(AssetHandle<AibouMaterial> handle, AibouMaterial material)
    {
        uint contentVersion = HotReloadFeature.IsSupported && _content is not null
            ? _content.GetMaterialVersion(handle)
            : 1u;
        if (contentVersion == 0u)
        {
            contentVersion = 1u;
        }

        return Resolve(handle, material, contentVersion);
    }

    /// <summary>
    /// Resolves a content-side <see cref="AibouMaterial"/> into a cached render-side <see cref="MaterialInstance"/>,
    /// updating the existing instance in place when <paramref name="contentVersion"/> differs from the cached version.
    /// </summary>
    /// <param name="handle">The material asset handle.</param>
    /// <param name="material">The CPU material asset.</param>
    /// <param name="contentVersion">The current content version of the material asset.</param>
    /// <returns>The resolved <see cref="MaterialInstance"/>.</returns>
    public MaterialInstance Resolve(AssetHandle<AibouMaterial> handle, AibouMaterial material, uint contentVersion)
    {
        ref CachedInstance existing = ref CollectionsMarshal.GetValueRefOrNullRef(_instances, handle.Id);
        if (!Unsafe.IsNullRef(ref existing))
        {
            if (!HotReloadFeature.IsSupported || existing.ContentVersion == contentVersion)
            {
                return existing.Instance;
            }

            ApplyMaterialToInstance(existing.Instance, material, isReload: true);
            existing.ContentVersion = contentVersion;
            return existing.Instance;
        }

        MaterialTemplate template;
        if (material.ShaderSurfaceContractId.HasValue || material.ShaderSurfaceId.HasValue)
        {
            if (material.ShaderSurfaceContractId is not { } stableContractId ||
                material.ShaderSurfaceId is not { } stableSurfaceId ||
                stableContractId == Guid.Empty ||
                stableSurfaceId == Guid.Empty)
            {
                throw new InvalidDataException("Material shader surface contract and surface IDs must be a non-empty pair.");
            }

            ShaderSurfaceReference surface = new(stableContractId, stableSurfaceId);
            if (!_surfaceTemplates.TryGetValue(surface, out template!))
            {
                throw new InvalidDataException(
                    $"Material references unregistered shader surface '{stableContractId:D}/{stableSurfaceId:D}'.");
            }
        }
        else
        {
            string templateName = !string.IsNullOrWhiteSpace(material.ShaderTemplate)
                ? material.ShaderTemplate
                : material.ShadingModel switch
                {
                    MaterialShadingModel.MToon => "Aibou/MToon",
                    MaterialShadingModel.Unlit => "Aibou/Unlit",
                    _ => "Aibou/Standard"
                };

            if (!_graphTemplates.TryGetValue(templateName, out template!) &&
                !_templates.TryGetValue(templateName, out template!))
            {
                ShaderAsset? customShader = _shaderLibrary.FindByName(templateName);
                if (customShader is not null)
                {
                    template = new MaterialTemplate(templateName, customShader, customShader.DefaultShadingModel);
                    _templates[templateName] = template;
                }
                else
                {
                    throw new InvalidDataException($"Material references unregistered shader template or graph asset ID '{templateName}'.");
                }
            }
        }

        MaterialShaderMapping mapping = MaterialShaderMapping.FromTemplate(material, template);
        var instance = new MaterialInstance(template, mapping.Features, mapping.State);
        ApplyMaterialToInstance(instance, material, isReload: false);

        _instances[handle.Id] = new CachedInstance { Instance = instance, ContentVersion = contentVersion };
        return instance;
    }

    private static void ApplyMaterialToInstance(MaterialInstance instance, AibouMaterial material, bool isReload)
    {
        instance.ClearCustomOverrides();
        MaterialTemplate template = instance.Template;
        ValidateSurfaceLayoutVersion(material, template);
        if (isReload)
        {
            MaterialShaderMapping mapping = MaterialShaderMapping.FromTemplate(material, template);
            instance.SetFeaturesInPlace(mapping.Features);
            instance.RenderState = mapping.State;
            instance.CustomData = template.DefaultCustomData;
        }

        instance.OutlineColor = material.Vectors.TryGetValue(MaterialParameterNames.OutlineColor, out Vector4 outlineColor) &&
            outlineColor.W > 0f
            ? new Vector3(outlineColor.X, outlineColor.Y, outlineColor.Z)
            : null;

        Vector4 emissive = material.GetVector(MaterialParameterNames.Emissive);
        float emissiveStrength = material.GetScalar(MaterialParameterNames.EmissiveStrength, 1f);
        float custom0 = material.GetScalar(MaterialParameterNames.Custom0);
        float custom1 = material.GetScalar(MaterialParameterNames.Custom1);
        Vector4 shade = material.GetVector(MaterialParameterNames.ShadeColor, new Vector4(0.65f, 0.58f, 0.72f, 1f));
        Vector4 rim = material.GetVector(MaterialParameterNames.RimColor, new Vector4(0.9f, 0.95f, 1f, 0f));

        uint prevBaseTex = isReload ? instance.Params.BaseTex : uint.MaxValue;
        uint prevNormalTex = isReload ? instance.Params.NormalTex : uint.MaxValue;
        uint prevEmissiveTex = isReload ? instance.Params.EmissiveTex : uint.MaxValue;
        uint prevMetalRoughTex = isReload ? instance.Params.MetalRoughTex : uint.MaxValue;
        uint prevRampTex = isReload ? instance.Params.RampTex : uint.MaxValue;
        uint prevIlmTex = isReload ? instance.Params.IlmTex : uint.MaxValue;
        uint prevSdfFaceTex = isReload ? instance.Params.SdfFaceTex : uint.MaxValue;
        uint prevCustomTex0 = isReload ? instance.Params.CustomTex0 : uint.MaxValue;

        instance.Params = new MaterialGpuParams
        {
            BaseColor = material.GetVector(MaterialParameterNames.BaseColor, Vector4.One),
            EmissiveCutoff = new Vector4(emissive.X * emissiveStrength, emissive.Y * emissiveStrength, emissive.Z * emissiveStrength, material.AlphaCutoff),
            Surface = new Vector4(material.GetScalar(MaterialParameterNames.Metallic), material.GetScalar(MaterialParameterNames.Roughness, 0.8f), material.GetScalar(MaterialParameterNames.NormalScale, 1f), material.GetScalar(MaterialParameterNames.OcclusionStrength, 1f)),
            Npr = new Vector4(material.GetScalar(MaterialParameterNames.ShadeShift, -0.1f), material.GetScalar(MaterialParameterNames.Toony, 0.85f), material.GetScalar(MaterialParameterNames.RimPower, 3f), material.GetScalar(MaterialParameterNames.OutlineWidth)),
            ShadeColor = new Vector4(shade.X, shade.Y, shade.Z, custom0),
            RimColor = new Vector4(rim.X, rim.Y, rim.Z, custom1),
            BaseTex = prevBaseTex,
            NormalTex = prevNormalTex,
            EmissiveTex = prevEmissiveTex,
            MetalRoughTex = prevMetalRoughTex,
            RampTex = prevRampTex,
            IlmTex = prevIlmTex,
            SdfFaceTex = prevSdfFaceTex,
            CustomTex0 = prevCustomTex0
        };
        instance.OutlineMinPixelWidth = material.GetScalar(MaterialParameterNames.OutlineMinPixelWidth);
        ApplyToonLighting(instance, material);
        instance.PrincipledProfile = default;
        if (template.ShadingModel == ShadingModelId.Pbr)
        {
            float mode = material.GetScalar(MaterialParameterNames.PrincipledMode);
            float weight = material.GetScalar(MaterialParameterNames.PrincipledWeight, 1f);
            float thickness = material.GetScalar(MaterialParameterNames.PrincipledThickness, 1f);
            float film = material.GetScalar(MaterialParameterNames.PrincipledFilmNm, 420f);
            if (mode != MathF.Floor(mode) || mode is < 0 or 10 or > 11 ||
                !(weight is >= 0 and <= 1 && thickness >= 0 && float.IsFinite(thickness) && film is >= 0 and <= 2000))
            {
                throw new InvalidOperationException($"Material '{material.Name}' has invalid principled parameters.");
            }
            instance.PrincipledProfile = mode > 0f ? new Vector4(weight, thickness, film, -mode) : default;
            if (material.Scalars.TryGetValue("waterWaveStrength", out float waves))
            {
                if (mode != 0f || !float.IsFinite(waves) || waves < 0f)
                {
                    throw new InvalidOperationException($"Material '{material.Name}' requires nonnegative water waves and no other principled mode.");
                }
                float extinction = material.GetScalar("waterExtinction");
                float speed = material.GetScalar("waterSpeed", 1f);
                if (!(extinction is >= 0f and <= 100f && speed is >= 0f and <= 10f))
                {
                    throw new InvalidOperationException($"Material '{material.Name}' has invalid water optics.");
                }
                // Zero extinction preserves the original normal-only mode on arbitrary meshes.
                instance.PrincipledProfile = new Vector4(waves, extinction, speed, -10f);
            }

            instance.SkinProfile = SkinDiffusionProfile.FromMaterial(material);
            instance.EyeOptics = EyeOpticsProfile.FromMaterial(material);
            instance.HairFiber = HairFiberProfile.FromMaterial(material);
            instance.FabricProfile = FabricMaterialProfile.FromMaterial(material);
            instance.PhysicalProfile = PhysicalMaterialProfile.FromMaterial(material);
            instance.CharacterLightControls = CharacterLightControls.FromMaterial(material);
        }

        foreach (var kv in material.Scalars)
        {
            if (TryGetMaterialCustomRow(kv.Key, out int customRow))
            {
                if (template.TryGetParameterId(kv.Key, out var customAlias))
                {
                    if (customAlias.Kind == MaterialParamKind.CustomScalar)
                    {
                        instance.SetScalar(customAlias, kv.Value);
                        continue;
                    }

                    if (customAlias.Kind == MaterialParamKind.CustomVector)
                    {
                        Vector4 vector = instance.CustomData[customAlias.Index];
                        vector.X = kv.Value;
                        instance.SetColor(customAlias, vector);
                        continue;
                    }

                    if (customAlias.Kind == MaterialParamKind.Scalar)
                    {
                        // Keep the legacy custom0/custom1 scalar aliases while exposing their values in the
                        // corresponding Float4 row. Graph-declared parameters take precedence above.
                        instance.SetScalar(customAlias, kv.Value);
                    }
                }

                instance.SetScalar(GetCustomRowScalarId(customRow), kv.Value);
                continue;
            }

            if (!template.TryGetParameterId(kv.Key, out var paramId))
            {
                if (string.Equals(kv.Key, MaterialParameterNames.EmissiveStrength, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(kv.Key, MaterialParameterNames.OutlineMinPixelWidth, StringComparison.OrdinalIgnoreCase) ||
                    ToonParameterNames.Contains(kv.Key) ||
                    PrincipledParameterNames.Contains(kv.Key))
                {
                    continue;
                }

                paramId = template.RegisterCustomScalar(kv.Key);
            }
            if (paramId.Kind is MaterialParamKind.CustomScalar or MaterialParamKind.Scalar)
            {
                instance.SetScalar(paramId, kv.Value);
            }
        }
        foreach (var kv in material.Vectors)
        {
            if (TryGetMaterialCustomRow(kv.Key, out int customRow))
            {
                if (template.TryGetParameterId(kv.Key, out var customAlias))
                {
                    if (customAlias.Kind == MaterialParamKind.CustomVector)
                    {
                        instance.SetColor(customAlias, kv.Value);
                    }
                    else if (customAlias.Kind == MaterialParamKind.Scalar)
                    {
                        // custom0/custom1 are legacy scalar parameters in built-in templates; their typed vector
                        // values are carried independently by MaterialCustomArray.
                        instance.SetColor(GetCustomRowVectorId(customRow), kv.Value);
                    }
                }
                else
                {
                    instance.SetColor(GetCustomRowVectorId(customRow), kv.Value);
                }
            }
            else if (template.TryGetParameterId(kv.Key, out var paramId) && paramId.Kind == MaterialParamKind.CustomVector)
            {
                instance.SetColor(paramId, kv.Value);
            }
        }

        if (isReload)
        {
            Span<AssetHandle<AibouTexture>> nextHandles = stackalloc AssetHandle<AibouTexture>[8];
            foreach (var kv in material.Textures)
            {
                if (TryResolveTextureSlot(template, kv.Key, out var slot))
                {
                    nextHandles[(int)slot] = kv.Value;
                }
            }

            for (int i = 0; i < 8; i++)
            {
                var slot = (MaterialTextureSlot)i;
                AssetHandle<AibouTexture> prevHandle = instance.GetAssetTexture(slot);
                AssetHandle<AibouTexture> nextHandle = nextHandles[i];
                if (prevHandle != nextHandle)
                {
                    instance.SetAssetTexture(slot, nextHandle);
                    instance.SetTexture(slot, RhiTextureHandle.Invalid, uint.MaxValue);
                    instance.SetBoundTextureVersion(slot, 0u);
                }
            }

            instance.BumpVersion();
        }
        else
        {
            foreach (var kv in material.Textures)
            {
                if (TryResolveTextureSlot(template, kv.Key, out var slot))
                {
                    instance.SetAssetTexture(slot, kv.Value);
                }
            }
        }
    }

    private static void ValidateSurfaceLayoutVersion(AibouMaterial material, MaterialTemplate template)
    {
        if (template.Surface is not { } surface)
        {
            if (material.ShaderSurfaceContractId.HasValue || material.ShaderSurfaceId.HasValue)
            {
                throw new InvalidDataException(
                    $"Material '{material.Name}' now references a shader surface, but its registered template '{template.Name}' is not surface-backed. Re-cook or migrate the material.");
            }

            return;
        }

        if (material.ShaderSurfaceContractId != surface.ContractAssetId ||
            material.ShaderSurfaceId != surface.SurfaceId)
        {
            throw new InvalidDataException(
                $"Material '{material.Name}' no longer references its registered shader surface '{surface.ContractAssetId:D}/{surface.SurfaceId:D}'. Re-cook or migrate the material.");
        }

        if (material.ShaderSurfaceLayoutVersion != template.SurfaceLayoutVersion)
        {
            throw new InvalidDataException(
                $"Material '{material.Name}' targets shader surface layout version {material.ShaderSurfaceLayoutVersion}, " +
                $"but the registered surface requires version {template.SurfaceLayoutVersion}. Re-cook the material with the current shader contract or migrate its surface parameters.");
        }
    }

    private static bool TryGetMaterialCustomRow(string name, out int row)
    {
        if (string.Equals(name, MaterialParameterNames.Custom0, StringComparison.OrdinalIgnoreCase))
        {
            row = 0;
            return true;
        }
        if (string.Equals(name, MaterialParameterNames.Custom1, StringComparison.OrdinalIgnoreCase))
        {
            row = 1;
            return true;
        }
        if (string.Equals(name, MaterialParameterNames.Custom2, StringComparison.OrdinalIgnoreCase))
        {
            row = 2;
            return true;
        }
        if (string.Equals(name, MaterialParameterNames.Custom3, StringComparison.OrdinalIgnoreCase))
        {
            row = 3;
            return true;
        }

        row = -1;
        return false;
    }

    private static MaterialParamId GetCustomRowScalarId(int row) =>
        new(row * 4, row * 16, MaterialParamKind.CustomScalar);

    private static MaterialParamId GetCustomRowVectorId(int row) =>
        new(row, row * 16, MaterialParamKind.CustomVector);

    private static readonly HashSet<string> PrincipledParameterNames = new(StringComparer.OrdinalIgnoreCase)
    {
        MaterialParameterNames.PrincipledMode,
        MaterialParameterNames.PrincipledWeight,
        MaterialParameterNames.PrincipledThickness,
        MaterialParameterNames.PrincipledFilmNm,
        MaterialParameterNames.PhysicalCoat,
        MaterialParameterNames.PhysicalCoatRoughness,
        MaterialParameterNames.PhysicalCoatIor,
        MaterialParameterNames.PhysicalAnisotropy,
        MaterialParameterNames.PhysicalRotation,
        MaterialParameterNames.PhysicalSheen,
        MaterialParameterNames.PhysicalTransmission,
        MaterialParameterNames.PhysicalIridescence,
        MaterialParameterNames.PhysicalFilmIor,
        "waterWaveStrength",
        "waterExtinction",
        "waterSpeed",
        MaterialParameterNames.SkinProfile,
        MaterialParameterNames.SkinDualLobeRoughness,
        MaterialParameterNames.SkinDualLobeWeight,
        MaterialParameterNames.SkinTransmission,
        MaterialParameterNames.EyeCorneaIor,
        MaterialParameterNames.EyeIrisDepth,
        MaterialParameterNames.EyeLimbusDarkening,
        MaterialParameterNames.EyeCorneaRoughness,
        MaterialParameterNames.HairCuticleShift,
        MaterialParameterNames.HairTransmission,
        MaterialParameterNames.HairSelfShadowStrength,
        MaterialParameterNames.HairLongitudinalRoughness,
        MaterialParameterNames.HairAzimuthalRoughness,
        MaterialParameterNames.FabricSheenRoughness,
        MaterialParameterNames.FabricSubsurfaceWrap,
        MaterialParameterNames.FabricTransmission,
        MaterialParameterNames.CharacterBacklightBoost,
        MaterialParameterNames.CharacterIndirectScale
    };

    private static readonly HashSet<string> ToonParameterNames = new(StringComparer.OrdinalIgnoreCase)
    {
        MaterialParameterNames.ToonLighting,
        MaterialParameterNames.ToonUnlitExposure,
        MaterialParameterNames.ToonUnlitShade,
        MaterialParameterNames.SubsurfaceProfile,
        MaterialParameterNames.SubsurfaceStrength,
        MaterialParameterNames.SubsurfaceThickness,
        MaterialParameterNames.SubsurfaceWrap,
        MaterialParameterNames.SubsurfaceTransmission,
        MaterialParameterNames.SubsurfaceFocus,
        MaterialParameterNames.SubsurfaceDistortion,
        MaterialParameterNames.SubsurfaceDepth
    };

    // Applies only the toon controls a material names, so runtime edits to unnamed controls survive a hot reload.
    private static void ApplyToonLighting(MaterialInstance instance, AibouMaterial material)
    {
        if (material.Scalars.TryGetValue(MaterialParameterNames.ToonLighting, out float mode))
        {
            if (mode < 0f || mode > (float)MaterialToonLighting.SubsurfaceProfile || mode != MathF.Floor(mode))
            {
                throw new InvalidDataException(
                    $"Material '{material.Name}' has invalid {MaterialParameterNames.ToonLighting} {mode}; expected 0 (lit), 1 (unlit), 2 (subsurface) or 3 (subsurface profile).");
            }

            instance.ToonLighting = (MaterialToonLighting)(uint)mode;
        }

        if (material.Scalars.TryGetValue(MaterialParameterNames.ToonUnlitExposure, out float exposure))
        {
            instance.ToonUnlitExposure = exposure;
        }

        if (material.Scalars.TryGetValue(MaterialParameterNames.ToonUnlitShade, out float shade))
        {
            instance.ToonUnlitShade = shade;
        }

        bool any = false;
        ToonSubsurfaceSettings sss = instance.Subsurface;
        if (material.Scalars.TryGetValue(MaterialParameterNames.SubsurfaceProfile, out float preset))
        {
            if (preset < 0f || preset > (float)ToonDiffusionProfile.Fur || preset != MathF.Floor(preset))
            {
                throw new InvalidDataException(
                    $"Material '{material.Name}' has invalid {MaterialParameterNames.SubsurfaceProfile} {preset}; expected 0 (skin), 1 (wax), 2 (jade) or 3 (fur).");
            }

            sss = ToonSubsurfaceSettings.FromProfile((ToonDiffusionProfile)(int)preset);
            any = true;
        }

        any |= TryScalar(material, MaterialParameterNames.SubsurfaceStrength, ref sss.Strength);
        any |= TryScalar(material, MaterialParameterNames.SubsurfaceThickness, ref sss.Thickness);
        any |= TryScalar(material, MaterialParameterNames.SubsurfaceWrap, ref sss.Wrap);
        any |= TryScalar(material, MaterialParameterNames.SubsurfaceTransmission, ref sss.Transmission);
        any |= TryScalar(material, MaterialParameterNames.SubsurfaceFocus, ref sss.TransmissionFocus);
        any |= TryScalar(material, MaterialParameterNames.SubsurfaceDistortion, ref sss.TransmissionDistortion);
        any |= TryScalar(material, MaterialParameterNames.SubsurfaceDepth, ref sss.EntryDepth);
        if (material.Vectors.TryGetValue(MaterialParameterNames.SubsurfaceColor, out Vector4 color))
        {
            sss.ScatterColor = new Vector3(color.X, color.Y, color.Z);
            any = true;
        }

        if (material.Vectors.TryGetValue(MaterialParameterNames.SubsurfaceRadius, out Vector4 radius))
        {
            sss.RadiusMillimeters = new Vector3(radius.X, radius.Y, radius.Z);
            sss.Falloff = radius.W;
            any = true;
        }

        if (any)
        {
            instance.Subsurface = sss;
        }

        static bool TryScalar(AibouMaterial material, string name, ref float field)
        {
            if (!material.Scalars.TryGetValue(name, out float value))
            {
                return false;
            }

            field = value;
            return true;
        }
    }

    private static bool TryResolveTextureSlot(MaterialTemplate template, string key, out MaterialTextureSlot slot)
    {
        if (template.TryGetTextureSlot(key, out slot))
        {
            return true;
        }

        if (string.Equals(key, MaterialParameterNames.BaseColor, StringComparison.OrdinalIgnoreCase))
        {
            slot = MaterialTextureSlot.BaseColor;
            return true;
        }
        if (string.Equals(key, MaterialParameterNames.Normal, StringComparison.OrdinalIgnoreCase))
        {
            slot = MaterialTextureSlot.Normal;
            return true;
        }
        if (string.Equals(key, MaterialParameterNames.Emissive, StringComparison.OrdinalIgnoreCase))
        {
            slot = MaterialTextureSlot.Emissive;
            return true;
        }
        if (string.Equals(key, MaterialParameterNames.MetalRough, StringComparison.OrdinalIgnoreCase))
        {
            slot = MaterialTextureSlot.MetalRough;
            return true;
        }
        if (string.Equals(key, MaterialParameterNames.Ramp, StringComparison.OrdinalIgnoreCase))
        {
            slot = MaterialTextureSlot.Ramp;
            return true;
        }
        if (string.Equals(key, MaterialParameterNames.Ilm, StringComparison.OrdinalIgnoreCase))
        {
            slot = MaterialTextureSlot.Ilm;
            return true;
        }
        if (string.Equals(key, MaterialParameterNames.SdfFace, StringComparison.OrdinalIgnoreCase))
        {
            slot = MaterialTextureSlot.SdfFace;
            return true;
        }
        if (string.Equals(key, MaterialParameterNames.Custom0, StringComparison.OrdinalIgnoreCase))
        {
            slot = MaterialTextureSlot.Custom0;
            return true;
        }
        slot = default;
        return false;
    }

    /// <summary>
    /// Clears all cached material instances (for example when resetting a scene).
    /// </summary>
    public void ClearInstances() => _instances.Clear();

    /// <summary>
    /// Removes the cached <see cref="MaterialInstance"/> of a content material handle, for example after releasing a
    /// runtime-derived material.
    /// </summary>
    /// <param name="handle">The content material handle.</param>
    /// <returns><see langword="true"/> if an instance was cached; otherwise <see langword="false"/>.</returns>
    public bool RemoveInstance(AssetHandle<AibouMaterial> handle) => _instances.Remove(handle.Id);

    /// <summary>
    /// Determines whether a template name resolves to a registered template or a shader library entry, rather than
    /// silently falling back to <c>Aibou/Standard</c>.
    /// </summary>
    /// <param name="name">The template name.</param>
    /// <returns><see langword="true"/> if <see cref="Resolve(AssetHandle{AibouMaterial}, AibouMaterial)"/> would use the template.</returns>
    public bool CanResolveTemplate(string name) =>
        !string.IsNullOrWhiteSpace(name) &&
        (_graphTemplates.ContainsKey(name) || _templates.ContainsKey(name) || _shaderLibrary.FindByName(name) is not null);

    /// <summary>Determines whether a stable generated surface has been registered.</summary>
    /// <param name="surface">The generated surface reference.</param>
    /// <returns><see langword="true"/> if the surface is registered; otherwise <see langword="false"/>.</returns>
    public bool CanResolveTemplate(ShaderSurfaceReference surface) => _surfaceTemplates.ContainsKey(surface);

    /// <summary>Determines whether a stable graph asset ID has been registered.</summary>
    /// <param name="assetId">The stable graph asset ID.</param>
    /// <returns><see langword="true"/> if the graph is registered; otherwise <see langword="false"/>.</returns>
    public bool CanResolveGraph(string assetId) =>
        !string.IsNullOrWhiteSpace(assetId) && _graphTemplates.ContainsKey(assetId);

    /// <summary>Gets the number of cached material instances.</summary>
    public int InstanceCount => _instances.Count;

}
