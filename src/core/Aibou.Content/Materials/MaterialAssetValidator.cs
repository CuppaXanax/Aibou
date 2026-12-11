using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Content.Materials;

/// <summary>
/// Validates <see cref="MaterialAssetDto"/> documents and converts them into runtime <see cref="AibouMaterial"/> assets.
/// </summary>
public static class MaterialAssetValidator
{
    private static readonly HashSet<string> BuiltInTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        "Aibou/Standard",
        "Aibou/MToon",
        "Aibou/Unlit"
    };

    private static readonly HashSet<string> KnownFeatures = new(StringComparer.OrdinalIgnoreCase)
    {
        "None",
        "Skinned",
        "Morph",
        "NormalMap",
        "AlphaTest",
        "Emissive",
        "MetalRoughMap",
        "MetalRoughTex",
        "Instanced",
        "DoubleSided",
        "ReceiveShadows",
        "ReceiveGi",
        "VertexColor"
    };

    /// <summary>
    /// Validates a deserialized <see cref="MaterialAssetDto"/>, throwing an <see cref="InvalidDataException"/> naming the invalid field on failure.
    /// </summary>
    /// <param name="dto">The material DTO to validate.</param>
    /// <param name="additionalTemplates">Optional set of custom shader template names registered by the application.</param>
    public static void Validate(MaterialAssetDto dto, IReadOnlySet<string>? additionalTemplates = null)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.Version != 1)
            throw new InvalidDataException($"Material field 'version' must be 1, but was {dto.Version}.");

        if (string.IsNullOrWhiteSpace(dto.Template))
            throw new InvalidDataException("Material field 'template' is required and cannot be empty.");

        bool templateKnown = BuiltInTemplates.Contains(dto.Template) ||
                             (additionalTemplates is not null && additionalTemplates.Contains(dto.Template));
        if (!templateKnown)
            throw new InvalidDataException($"Material field 'template' specifies unknown template '{dto.Template}'.");

        if (dto.Features is not null)
        {
            for (int i = 0; i < dto.Features.Length; i++)
            {
                string feature = dto.Features[i];
                if (string.IsNullOrWhiteSpace(feature) || !KnownFeatures.Contains(feature))
                    throw new InvalidDataException($"Material field 'features[{i}]' specifies unknown feature '{feature}'.");
            }
        }

        if (dto.Params is not null)
        {
            if (dto.Params.BaseColor is not null && dto.Params.BaseColor.Length != 4)
                throw new InvalidDataException($"Material field 'params.baseColor' must have 4 elements, but had {dto.Params.BaseColor.Length}.");

            if (dto.Params.Emissive is not null && dto.Params.Emissive.Length != 3)
                throw new InvalidDataException($"Material field 'params.emissive' must have 3 elements, but had {dto.Params.Emissive.Length}.");

            if (dto.Params.ShadeColor is not null && dto.Params.ShadeColor.Length != 3 && dto.Params.ShadeColor.Length != 4)
                throw new InvalidDataException($"Material field 'params.shadeColor' must have 3 or 4 elements, but had {dto.Params.ShadeColor.Length}.");

            if (dto.Params.RimColor is not null && dto.Params.RimColor.Length != 3)
                throw new InvalidDataException($"Material field 'params.rimColor' must have 3 elements, but had {dto.Params.RimColor.Length}.");
        }
    }

    /// <summary>
    /// Converts a validated <see cref="MaterialAssetDto"/> into an <see cref="AibouMaterial"/> instance.
    /// </summary>
    /// <param name="dto">The validated material DTO.</param>
    /// <param name="fallbackName">Fallback material name when <see cref="MaterialAssetDto.Name"/> is empty.</param>
    /// <returns>The constructed <see cref="AibouMaterial"/>.</returns>
    public static AibouMaterial ToMaterial(MaterialAssetDto dto, string fallbackName)
    {
        var p = dto.Params;

        Vector4 baseColor = p?.BaseColor is { Length: 4 } bc
            ? new Vector4(bc[0], bc[1], bc[2], bc[3])
            : Vector4.One;

        Vector3 emissive = p?.Emissive is { Length: 3 } em
            ? new Vector3(em[0], em[1], em[2])
            : Vector3.Zero;

        Vector4 shadeColor = p?.ShadeColor switch
        {
            { Length: 4 } sc => new Vector4(sc[0], sc[1], sc[2], sc[3]),
            { Length: 3 } sc => new Vector4(sc[0], sc[1], sc[2], 1.0f),
            _ => new Vector4(0.65f, 0.58f, 0.72f, 1.0f)
        };

        Vector3 rimColor = p?.RimColor is { Length: 3 } rc
            ? new Vector3(rc[0], rc[1], rc[2])
            : new Vector3(0.9f, 0.95f, 1.0f);

        MaterialShadingModel shadingModel = dto.Template?.ToUpperInvariant() switch
        {
            "AIBOU/MTOON" => MaterialShadingModel.MToon,
            "AIBOU/UNLIT" => MaterialShadingModel.Unlit,
            "AIBOU/STANDARD" => MaterialShadingModel.PbrMetallicRoughness,
            _ => MaterialShadingModel.Custom
        };

        float[]? customScalars = null;
        Dictionary<string, float>? customNamed = null;
        if (dto.Custom is { Count: > 0 })
        {
            customNamed = new Dictionary<string, float>(dto.Custom, StringComparer.OrdinalIgnoreCase);
            customScalars = new float[dto.Custom.Count];
            int idx = 0;
            foreach (var kv in dto.Custom)
            {
                customScalars[idx++] = kv.Value;
            }
        }

        return new AibouMaterial
        {
            Name = string.IsNullOrWhiteSpace(dto.Name) ? fallbackName : dto.Name,
            ShadingModel = shadingModel,
            ShaderTemplate = dto.Template,
            BlendMode = dto.Blend,
            CullMode = dto.Cull,
            FeatureOverrides = dto.Features is { Length: > 0 } ? [.. dto.Features] : null,
            BaseColorFactor = baseColor,
            MetallicFactor = p?.Metallic ?? 0.0f,
            RoughnessFactor = p?.Roughness ?? 0.8f,
            NormalScale = p?.NormalScale ?? 1.0f,
            OcclusionStrength = p?.OcclusionStrength ?? 1.0f,
            EmissiveFactor = emissive,
            EmissiveStrength = p?.EmissiveStrength ?? 1.0f,
            MToonShadeColor = shadeColor,
            MToonShadingShift = p?.ShadeShift ?? -0.1f,
            MToonShadingToony = p?.Toony ?? 0.85f,
            MToonRimColor = rimColor,
            MToonRimFresnelPower = p?.RimPower ?? 3.0f,
            MToonOutlineWidth = p?.OutlineWidth ?? 0.004f,
            AlphaCutoff = dto.AlphaCutoff,
            DoubleSided = dto.Cull == MaterialCullMode.None,
            CustomScalars = customScalars,
            CustomNamedScalars = customNamed
        };
    }
}
