using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Materials;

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
        if (material.GetVector(MaterialParameterNames.Emissive).LengthSquared() > 1e-8f || material.GetTexture(MaterialParameterNames.Emissive).IsValid)
            features |= ShaderFeatureFlags.Emissive;
        if (material.GetTexture(MaterialParameterNames.Normal).IsValid)
            features |= ShaderFeatureFlags.NormalMap;
        if (material.GetTexture(MaterialParameterNames.MetalRough).IsValid)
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
        if (material.Vectors.TryGetValue(MaterialParameterNames.OutlineColor, out Vector4 outlineColor) &&
            outlineColor.W > 0f)
        {
            instance.OutlineColor = new Vector3(outlineColor.X, outlineColor.Y, outlineColor.Z);
        }
        Vector4 emissive = material.GetVector(MaterialParameterNames.Emissive);
        float emissiveStrength = material.GetScalar(MaterialParameterNames.EmissiveStrength, 1f);
        float custom0 = material.GetScalar(MaterialParameterNames.Custom0);
        float custom1 = material.GetScalar(MaterialParameterNames.Custom1);
        Vector4 shade = material.GetVector(MaterialParameterNames.ShadeColor, new Vector4(0.65f, 0.58f, 0.72f, 1f));
        Vector4 rim = material.GetVector(MaterialParameterNames.RimColor, new Vector4(0.9f, 0.95f, 1f, 0f));

        instance.Params = new MaterialGpuParams
        {
            BaseColor = material.GetVector(MaterialParameterNames.BaseColor, Vector4.One),
            EmissiveCutoff = new Vector4(emissive.X * emissiveStrength, emissive.Y * emissiveStrength, emissive.Z * emissiveStrength, material.AlphaCutoff),
            Surface = new Vector4(material.GetScalar(MaterialParameterNames.Metallic), material.GetScalar(MaterialParameterNames.Roughness, 0.8f), material.GetScalar(MaterialParameterNames.NormalScale, 1f), material.GetScalar(MaterialParameterNames.OcclusionStrength, 1f)),
            Npr = new Vector4(material.GetScalar(MaterialParameterNames.ShadeShift, -0.1f), material.GetScalar(MaterialParameterNames.Toony, 0.85f), material.GetScalar(MaterialParameterNames.RimPower, 3f), material.GetScalar(MaterialParameterNames.OutlineWidth)),
            ShadeColor = new Vector4(shade.X, shade.Y, shade.Z, custom0),
            RimColor = new Vector4(rim.X, rim.Y, rim.Z, custom1),
            BaseTex = uint.MaxValue,
            NormalTex = uint.MaxValue,
            EmissiveTex = uint.MaxValue,
            MetalRoughTex = uint.MaxValue,
            RampTex = uint.MaxValue,
            IlmTex = uint.MaxValue,
            SdfFaceTex = uint.MaxValue,
            CustomTex0 = uint.MaxValue
        };

        foreach (var kv in material.Scalars)
        {
            if (!template.TryGetParameterId(kv.Key, out var paramId))
            {
                if (string.Equals(kv.Key, MaterialParameterNames.EmissiveStrength, StringComparison.OrdinalIgnoreCase))
                    continue;
                paramId = template.RegisterCustomScalar(kv.Key);
            }
            if (paramId.Kind is MaterialParamKind.CustomScalar or MaterialParamKind.Scalar)
                instance.SetScalar(paramId, kv.Value);
        }
        foreach (var kv in material.Vectors)
        {
            if (template.TryGetParameterId(kv.Key, out var paramId) && paramId.Kind == MaterialParamKind.CustomVector)
                instance.SetColor(paramId, kv.Value);
        }

        foreach (var kv in material.Textures)
        {
            MaterialTextureSlot slot;
            if (!template.TryGetTextureSlot(kv.Key, out slot))
            {
                if (string.Equals(kv.Key, MaterialParameterNames.BaseColor, StringComparison.OrdinalIgnoreCase)) slot = MaterialTextureSlot.BaseColor;
                else if (string.Equals(kv.Key, MaterialParameterNames.Normal, StringComparison.OrdinalIgnoreCase)) slot = MaterialTextureSlot.Normal;
                else if (string.Equals(kv.Key, MaterialParameterNames.Emissive, StringComparison.OrdinalIgnoreCase)) slot = MaterialTextureSlot.Emissive;
                else if (string.Equals(kv.Key, MaterialParameterNames.MetalRough, StringComparison.OrdinalIgnoreCase)) slot = MaterialTextureSlot.MetalRough;
                else if (string.Equals(kv.Key, MaterialParameterNames.Ramp, StringComparison.OrdinalIgnoreCase)) slot = MaterialTextureSlot.Ramp;
                else if (string.Equals(kv.Key, MaterialParameterNames.Ilm, StringComparison.OrdinalIgnoreCase)) slot = MaterialTextureSlot.Ilm;
                else if (string.Equals(kv.Key, MaterialParameterNames.SdfFace, StringComparison.OrdinalIgnoreCase)) slot = MaterialTextureSlot.SdfFace;
                else if (string.Equals(kv.Key, MaterialParameterNames.Custom0, StringComparison.OrdinalIgnoreCase)) slot = MaterialTextureSlot.Custom0;
                else continue;
            }
            instance.SetAssetTexture(slot, kv.Value);
        }

        _instances[handle.Id] = instance;
        return instance;
    }

    /// <summary>
    /// Clears all cached material instances (for example when resetting a scene).
    /// </summary>
    public void ClearInstances() => _instances.Clear();
}
