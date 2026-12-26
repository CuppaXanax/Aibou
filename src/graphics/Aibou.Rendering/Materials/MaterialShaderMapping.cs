using Aibou.Content.Assets;
using Aibou.Content.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rendering.Materials;

/// <summary>Shader permutation and fixed-function state derived from one material and its resolved shader template.</summary>
public readonly struct MaterialShaderMapping
{
    /// <summary>Gets the normalized feature flags derived from the material.</summary>
    public ShaderFeatureFlags Features { get; }
    /// <summary>Gets the resolved shading model.</summary>
    public ShadingModelId ShadingModel { get; }
    /// <summary>Gets the fixed-function render state derived from the material.</summary>
    public RenderStateKey State { get; }

    /// <summary>Initializes a material shader mapping.</summary>
    /// <param name="features">The normalized shader features.</param>
    /// <param name="shadingModel">The resolved shading model.</param>
    /// <param name="state">The fixed-function render state.</param>
    public MaterialShaderMapping(
        ShaderFeatureFlags features,
        ShadingModelId shadingModel,
        RenderStateKey state)
    {
        Features = features;
        ShadingModel = shadingModel;
        State = state;
    }

    /// <summary>Derives shader inputs using the same fallback template choice as material registration.</summary>
    public static MaterialShaderMapping FromMaterial(AibouMaterial material, ShaderAsset shader)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(shader);

        ShadingModelId shadingModel = !string.IsNullOrWhiteSpace(material.ShaderTemplate)
            ? shader.DefaultShadingModel
            : material.ShadingModel switch
            {
                MaterialShadingModel.MToon => ShadingModelId.MToon,
                MaterialShadingModel.Unlit => ShadingModelId.Unlit,
                MaterialShadingModel.Custom => ShadingModelId.Custom,
                _ => ShadingModelId.Pbr
            };
        return Derive(material, shadingModel, shader.Graph?.Domain ?? MaterialDomain.Surface);
    }

    /// <summary>Derives shader inputs from the resolved template selected by material registration.</summary>
    public static MaterialShaderMapping FromTemplate(AibouMaterial material, MaterialTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return Derive(material, template.ShadingModel, template.Domain);
    }

    /// <summary>Derives shader feature flags implied by declared built-in texture slots in a material asset.</summary>
    public static ShaderFeatureFlags GetDeclaredTextureFeatures(MaterialAssetDto material)
    {
        ArgumentNullException.ThrowIfNull(material);
        ShaderFeatureFlags features = ShaderFeatureFlags.None;
        if (HasTexture(material, MaterialParameterNames.Normal))
        {
            features |= ShaderFeatureFlags.NormalMap;
        }
        if (HasTexture(material, MaterialParameterNames.MetalRough))
        {
            features |= ShaderFeatureFlags.MetalRoughTex;
        }
        if (HasTexture(material, MaterialParameterNames.Emissive))
        {
            features |= ShaderFeatureFlags.Emissive;
        }
        return features;
    }

    private static bool HasTexture(MaterialAssetDto material, string slot) =>
        material.Textures is not null &&
        material.Textures.Any(pair =>
            string.Equals(pair.Key, slot, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(pair.Value));

    private static MaterialShaderMapping Derive(AibouMaterial material, ShadingModelId shadingModel, MaterialDomain domain)
    {
        ArgumentNullException.ThrowIfNull(material);

        ShaderFeatureFlags features = ShaderFeatureFlags.None;
        if (material.AlphaCutoff > 0.001f)
        {
            features |= ShaderFeatureFlags.AlphaTest;
        }
        if (material.GetVector(MaterialParameterNames.Emissive).LengthSquared() > 1e-8f ||
            material.GetTexture(MaterialParameterNames.Emissive).IsValid)
        {
            features |= ShaderFeatureFlags.Emissive;
        }
        if (material.GetTexture(MaterialParameterNames.Normal).IsValid)
        {
            features |= ShaderFeatureFlags.NormalMap;
        }
        if (material.GetTexture(MaterialParameterNames.MetalRough).IsValid)
        {
            features |= ShaderFeatureFlags.MetalRoughTex;
        }
        if (material.DoubleSided)
        {
            features |= ShaderFeatureFlags.DoubleSided;
        }
        if (material.FeatureOverrides is not null)
        {
            for (int i = 0; i < material.FeatureOverrides.Length; i++)
            {
                string feature = material.FeatureOverrides[i];
                if (string.Equals(feature, "MetalRoughMap", StringComparison.OrdinalIgnoreCase))
                {
                    features |= ShaderFeatureFlags.MetalRoughTex;
                }
                else if (Enum.TryParse(feature, ignoreCase: true, out ShaderFeatureFlags parsed))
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
        RhiCullMode cullMode = material.CullMode switch
        {
            MaterialCullMode.Back => RhiCullMode.Back,
            MaterialCullMode.Front => RhiCullMode.Front,
            MaterialCullMode.None => RhiCullMode.None,
            _ => RhiCullMode.None
        };
        if (domain is MaterialDomain.Decal or MaterialDomain.Volume or MaterialDomain.Canvas or MaterialDomain.Particle)
        {
            cullMode = RhiCullMode.None;
            if (blendMode == RhiBlendMode.Opaque)
            {
                blendMode = RhiBlendMode.AlphaBlend;
            }
        }
        RhiDepthMode depthMode = blendMode == RhiBlendMode.Opaque
            ? RhiDepthMode.ReadWriteLessEqual
            : RhiDepthMode.ReadOnlyLessEqual;

        return new MaterialShaderMapping(
            features,
            shadingModel,
            RenderStateKey.Create(cullMode, blendMode, depthMode));
    }
}
