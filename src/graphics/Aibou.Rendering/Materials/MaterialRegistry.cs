using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Manages registered <see cref="MaterialTemplate"/> definitions and lazily resolves <see cref="AibouMaterial"/> content assets into render-side <see cref="MaterialInstance"/> objects.
/// </summary>
public sealed class MaterialRegistry
{
    private readonly ShaderLibrary _shaderLibrary;
    private readonly Dictionary<string, MaterialTemplate> _templates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, MaterialInstance> _instances = new();

    /// <summary>
    /// Initializes a new <see cref="MaterialRegistry"/> pre-populated with built-in templates (<c>Aibou/Standard</c>, <c>Aibou/MToon</c>, <c>Aibou/Unlit</c>).
    /// </summary>
    /// <param name="shaderLibrary">The shader library providing backing <see cref="ShaderAsset"/> instances.</param>
    public MaterialRegistry(ShaderLibrary shaderLibrary)
    {
        ArgumentNullException.ThrowIfNull(shaderLibrary);
        _shaderLibrary = shaderLibrary;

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
    /// Attempts to look up a registered material template by name.
    /// </summary>
    /// <param name="name">The template name.</param>
    /// <param name="template">Receives the template when found.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    public bool TryGetTemplate(string name, out MaterialTemplate? template) =>
        _templates.TryGetValue(name, out template);

    /// <summary>
    /// Associates an explicit <see cref="MaterialInstance"/> with a content material handle.
    /// </summary>
    /// <param name="handle">The content material handle.</param>
    /// <param name="instance">The material instance.</param>
    public void RegisterInstance(AssetHandle<AibouMaterial> handle, MaterialInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        _instances[handle.Id] = instance;
    }

    /// <summary>
    /// Attempts to retrieve an already-resolved <see cref="MaterialInstance"/> for a content material handle.
    /// </summary>
    /// <param name="handle">The content material handle.</param>
    /// <param name="instance">Receives the material instance when present.</param>
    /// <returns><see langword="true"/> if resolved; otherwise <see langword="false"/>.</returns>
    public bool TryGetInstance(AssetHandle<AibouMaterial> handle, out MaterialInstance? instance) =>
        _instances.TryGetValue(handle.Id, out instance);

    /// <summary>
    /// Resolves a content-side <see cref="AibouMaterial"/> into a cached render-side <see cref="MaterialInstance"/>,
    /// preserving legacy <see cref="RhiCullMode.None"/> when no explicit cull mode is set.
    /// </summary>
    /// <param name="handle">The material asset handle.</param>
    /// <param name="material">The CPU material asset.</param>
    /// <returns>The resolved <see cref="MaterialInstance"/>.</returns>
    public MaterialInstance Resolve(AssetHandle<AibouMaterial> handle, AibouMaterial material)
    {
        if (_instances.TryGetValue(handle.Id, out var existing))
            return existing;

        string templateName = !string.IsNullOrWhiteSpace(material.ShaderTemplate)
            ? material.ShaderTemplate
            : material.ShadingModel switch
            {
                MaterialShadingModel.MToon => "Aibou/MToon",
                MaterialShadingModel.Unlit => "Aibou/Unlit",
                _ => "Aibou/Standard"
            };

        if (!_templates.TryGetValue(templateName, out var template))
        {
            ShaderAsset? customShader = _shaderLibrary.FindByName(templateName);
            if (customShader is not null)
            {
                template = new MaterialTemplate(templateName, customShader, customShader.DefaultShadingModel);
                _templates[templateName] = template;
            }
            else
            {
                template = _templates[ShaderLibrary.StandardTemplateName];
            }
        }

        ShaderFeatureFlags features = ShaderFeatureFlags.None;
        if (material.AlphaCutoff > 0.001f)
            features |= ShaderFeatureFlags.AlphaTest;
        if (material.EmissiveFactor.LengthSquared() > 1e-8f || material.EmissiveTexture.IsValid)
            features |= ShaderFeatureFlags.Emissive;
        if (material.NormalTexture.IsValid)
            features |= ShaderFeatureFlags.NormalMap;
        if (material.MetalRoughTexture.IsValid)
            features |= ShaderFeatureFlags.MetalRoughTex;
        if (material.DoubleSided)
            features |= ShaderFeatureFlags.DoubleSided;

        if (material.FeatureOverrides is not null)
        {
            for (int i = 0; i < material.FeatureOverrides.Length; i++)
            {
                string fName = material.FeatureOverrides[i];
                if (string.Equals(fName, "MetalRoughMap", StringComparison.OrdinalIgnoreCase))
                {
                    features |= ShaderFeatureFlags.MetalRoughTex;
                }
                else if (Enum.TryParse<ShaderFeatureFlags>(fName, ignoreCase: true, out var parsed))
                {
                    features |= parsed;
                }
            }
        }

        RhiBlendMode blendMode = material.BlendMode switch
        {
            MaterialBlendMode.AlphaBlend => RhiBlendMode.AlphaBlend,
            MaterialBlendMode.Additive => RhiBlendMode.Additive,
            _ => RhiBlendMode.Opaque
        };

        // Preserve RhiCullMode.None unless CullMode is explicitly set on the material asset.
        RhiCullMode cullMode = material.CullMode switch
        {
            MaterialCullMode.Back => RhiCullMode.Back,
            MaterialCullMode.Front => RhiCullMode.Front,
            MaterialCullMode.None => RhiCullMode.None,
            _ => RhiCullMode.None
        };

        RhiDepthMode depthMode = blendMode == RhiBlendMode.Opaque
            ? RhiDepthMode.ReadWriteLessEqual
            : RhiDepthMode.ReadOnlyLessEqual;

        var renderState = RenderStateKey.Create(cullMode, blendMode, depthMode);

        var instance = new MaterialInstance(template, features, renderState);
        Vector3 emissiveScaled = material.EmissiveFactor * material.EmissiveStrength;
        float custom0 = material.CustomScalars is { Length: > 0 } ? material.CustomScalars[0] : 0.0f;
        float custom1 = material.CustomScalars is { Length: > 1 } ? material.CustomScalars[1] : 0.0f;

        instance.Params = new MaterialGpuParams
        {
            BaseColor = material.BaseColorFactor,
            EmissiveCutoff = new Vector4(emissiveScaled.X, emissiveScaled.Y, emissiveScaled.Z, material.AlphaCutoff),
            Surface = new Vector4(material.MetallicFactor, material.RoughnessFactor, material.NormalScale, material.OcclusionStrength),
            Npr = new Vector4(material.MToonShadingShift, material.MToonShadingToony, material.MToonRimFresnelPower, material.MToonOutlineWidth),
            ShadeColor = new Vector4(material.MToonShadeColor.X, material.MToonShadeColor.Y, material.MToonShadeColor.Z, custom0),
            RimColor = new Vector4(material.MToonRimColor.X, material.MToonRimColor.Y, material.MToonRimColor.Z, custom1),
            BaseTex = uint.MaxValue,
            NormalTex = uint.MaxValue,
            EmissiveTex = uint.MaxValue,
            MetalRoughTex = uint.MaxValue,
            RampTex = uint.MaxValue,
            IlmTex = uint.MaxValue,
            SdfFaceTex = uint.MaxValue,
            CustomTex0 = uint.MaxValue
        };

        if (material.CustomNamedScalars is not null)
        {
            foreach (var kv in material.CustomNamedScalars)
            {
                if (!template.TryGetParameterId(kv.Key, out var paramId))
                {
                    paramId = template.RegisterCustomScalar(kv.Key);
                }
                instance.SetScalar(paramId, kv.Value);
            }
        }

        _instances[handle.Id] = instance;
        return instance;
    }

    /// <summary>
    /// Clears all cached material instances (for example when resetting a scene).
    /// </summary>
    public void ClearInstances() => _instances.Clear();
}
