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
    /// <param name="allowUnresolvedTemplateIds">Defer template lookup until the complete material catalog is available.</param>
    public static void Validate(
        MaterialAssetDto dto,
        IReadOnlySet<string>? additionalTemplates = null,
        bool allowUnresolvedTemplateIds = false)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.Version != 1)
        {
            throw new InvalidDataException($"Material field 'version' must be 1, but was {dto.Version}.");
        }

        if ((dto.Template is null) == (dto.Surface is null))
        {
            throw new InvalidDataException("Material must specify exactly one of 'template' or 'surface'.");
        }

        if (dto.Template is not null)
        {
            if (string.IsNullOrWhiteSpace(dto.Template))
            {
                throw new InvalidDataException("Material field 'template' cannot be empty.");
            }

            bool templateKnown = BuiltInTemplates.Contains(dto.Template) ||
                                 (additionalTemplates is not null && additionalTemplates.Contains(dto.Template)) ||
                                 allowUnresolvedTemplateIds;
            if (!templateKnown)
            {
                throw new InvalidDataException($"Material field 'template' specifies unknown template '{dto.Template}'.");
            }
        }
        else if (dto.Surface is { } surface &&
                 (!IsCanonicalGuid(surface.ContractId) || !IsCanonicalGuid(surface.SurfaceId)))
        {
            throw new InvalidDataException(
                "Material field 'surface' must contain canonical GUID values for both 'contractId' and 'surfaceId'.");
        }
        else if (dto.Surface is { LayoutVersion: < 1 })
        {
            throw new InvalidDataException(
                $"Material field 'surface.layoutVersion' must be at least 1, but was {dto.Surface.LayoutVersion}.");
        }

        if (dto.Features is not null)
        {
            for (int i = 0; i < dto.Features.Length; i++)
            {
                string feature = dto.Features[i];
                if (string.IsNullOrWhiteSpace(feature) || !KnownFeatures.Contains(feature))
                {
                    throw new InvalidDataException($"Material field 'features[{i}]' specifies unknown feature '{feature}'.");
                }
            }
        }

        if (dto.Params is not null)
        {
            if (dto.Params.BaseColor is not null && dto.Params.BaseColor.Length != 4)
            {
                throw new InvalidDataException($"Material field 'params.baseColor' must have 4 elements, but had {dto.Params.BaseColor.Length}.");
            }

            if (dto.Params.Emissive is not null && dto.Params.Emissive.Length != 3)
            {
                throw new InvalidDataException($"Material field 'params.emissive' must have 3 elements, but had {dto.Params.Emissive.Length}.");
            }

            if (dto.Params.ShadeColor is not null && dto.Params.ShadeColor.Length != 3 && dto.Params.ShadeColor.Length != 4)
            {
                throw new InvalidDataException($"Material field 'params.shadeColor' must have 3 or 4 elements, but had {dto.Params.ShadeColor.Length}.");
            }

            if (dto.Params.RimColor is not null && dto.Params.RimColor.Length != 3)
            {
                throw new InvalidDataException($"Material field 'params.rimColor' must have 3 elements, but had {dto.Params.RimColor.Length}.");
            }
        }
        if (dto.Vectors is not null)
        {
            foreach (var (name, value) in dto.Vectors)
            {
                if (value is not { Length: 4 })
                {
                    throw new InvalidDataException($"Material field 'vectors.{name}' must have 4 elements.");
                }
                if (string.Equals(name, MaterialParameterNames.PhysicalAbsorption, StringComparison.OrdinalIgnoreCase) &&
                    value.Any(x => !float.IsFinite(x) || x is < 0f or > 10000f))
                {
                    throw new InvalidDataException($"Material field 'vectors.{name}' requires finite coefficients in [0, 10000].");
                }
            }
        }

        if (dto.Scalars is not null)
        {
            ValidateModeScalar(dto.Scalars, MaterialParameterNames.ToonLighting, 3,
                "0 (lit), 1 (unlit), 2 (subsurface) or 3 (subsurface profile)");
            ValidateModeScalar(dto.Scalars, MaterialParameterNames.SubsurfaceProfile, 3,
                "0 (skin), 1 (wax), 2 (jade) or 3 (fur)");
            ValidateModeScalar(dto.Scalars, MaterialParameterNames.PrincipledMode, 11,
                "an integer in 0..9 or 11", excluded: 10);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PhysicalCoat, 0f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PhysicalCoatRoughness, 0.04f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PhysicalCoatIor, 1f, 3f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PhysicalAnisotropy, -0.99f, 0.99f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PhysicalRotation, -MathF.Tau, MathF.Tau);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PhysicalSheen, 0f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PhysicalTransmission, 0f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PhysicalIridescence, 0f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PhysicalFilmIor, 1f, 3f);
            ValidateModeScalar(dto.Scalars, MaterialParameterNames.SkinProfile, 4,
                "0 (default), 1 (caucasian), 2 (warm), 3 (deep) or 4 (stylized)");
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PrincipledWeight, 0f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PrincipledThickness, 0f, 100f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.PrincipledFilmNm, 0f, 2000f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.SkinDualLobeRoughness, 0.04f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.SkinDualLobeWeight, 0f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.SkinTransmission, 0f, 4f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.EyeCorneaIor, 1f, 2f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.EyeIrisDepth, 0f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.EyeLimbusDarkening, 0f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.EyeCorneaRoughness, 0.02f, 0.5f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.HairCuticleShift, -0.35f, 0.35f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.HairTransmission, 0f, 4f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.HairSelfShadowStrength, 0f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.HairLongitudinalRoughness, 0.04f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.HairAzimuthalRoughness, 0.04f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.FabricSheenRoughness, 0.1f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.FabricSubsurfaceWrap, 0f, 1f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.FabricTransmission, 0f, 2f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.CharacterBacklightBoost, 0f, 4f);
            ValidateRangeScalar(dto.Scalars, MaterialParameterNames.CharacterIndirectScale, 0f, 4f);
            if (dto.Scalars.Keys.Any(key => string.Equals(key, MaterialParameterNames.ToonLighting, StringComparison.OrdinalIgnoreCase)) &&
                dto.Surface is null &&
                !string.Equals(dto.Template, "Aibou/MToon", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"Material field 'scalars.{MaterialParameterNames.ToonLighting}' requires template 'Aibou/MToon', but the template is '{dto.Template}'.");
            }
        }
    }

    private static void ValidateRangeScalar(Dictionary<string, float> scalars, string name, float min, float max)
    {
        foreach (var (key, value) in scalars)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase) &&
                (!float.IsFinite(value) || value < min || value > max))
            {
                throw new InvalidDataException($"Material field 'scalars.{name}' must be finite and in [{min}, {max}], but was {value}.");
            }
        }
    }

    private static void ValidateModeScalar(Dictionary<string, float> scalars, string name, int max, string allowed, int excluded = -1)
    {
        foreach (var (key, value) in scalars)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase) &&
                (value < 0f || value > max || value == excluded || value != MathF.Floor(value)))
            {
                throw new InvalidDataException($"Material field 'scalars.{name}' must be {allowed}, but was {value}.");
            }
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

        var material = new AibouMaterial
        {
            Name = string.IsNullOrWhiteSpace(dto.Name) ? fallbackName : dto.Name,
            ShadingModel = shadingModel,
            ShaderTemplate = dto.Template,
            ShaderSurfaceContractId = dto.Surface is { } surface ? Guid.ParseExact(surface.ContractId, "D") : null,
            ShaderSurfaceId = dto.Surface is { } surfaceId ? Guid.ParseExact(surfaceId.SurfaceId, "D") : null,
            ShaderSurfaceLayoutVersion = dto.Surface?.LayoutVersion ?? 1,
            BlendMode = dto.Blend,
            CullMode = dto.Cull,
            FeatureOverrides = dto.Features is { Length: > 0 } ? [.. dto.Features] : null,
            AlphaCutoff = dto.AlphaCutoff,
            DoubleSided = dto.Cull == MaterialCullMode.None
        };
        material.SetVector(MaterialParameterNames.BaseColor, baseColor);
        material.SetVector(MaterialParameterNames.Emissive, new Vector4(emissive, 0f));
        material.SetVector(MaterialParameterNames.ShadeColor, shadeColor);
        material.SetVector(MaterialParameterNames.RimColor, new Vector4(rimColor, 0f));
        material.SetScalar(MaterialParameterNames.Metallic, p?.Metallic ?? 0f);
        material.SetScalar(MaterialParameterNames.Roughness, p?.Roughness ?? 0.8f);
        material.SetScalar(MaterialParameterNames.NormalScale, p?.NormalScale ?? 1f);
        material.SetScalar(MaterialParameterNames.OcclusionStrength, p?.OcclusionStrength ?? 1f);
        material.SetScalar(MaterialParameterNames.EmissiveStrength, p?.EmissiveStrength ?? 1f);
        material.SetScalar(MaterialParameterNames.ShadeShift, p?.ShadeShift ?? -0.1f);
        material.SetScalar(MaterialParameterNames.Toony, p?.Toony ?? 0.85f);
        material.SetScalar(MaterialParameterNames.RimPower, p?.RimPower ?? 3f);
        material.SetScalar(MaterialParameterNames.OutlineWidth, p?.OutlineWidth ?? 0f);
        if (dto.Custom is not null)
        {
            foreach (var (name, value) in dto.Custom)
            {
                material.SetScalar(name, value);
            }
        }

        if (dto.Scalars is not null)
        {
            foreach (var (name, value) in dto.Scalars)
            {
                material.SetScalar(name, value);
            }
        }

        if (dto.Vectors is not null)
        {
            foreach (var (name, value) in dto.Vectors)
            {
                material.SetVector(name, new Vector4(value[0], value[1], value[2], value[3]));
            }
        }

        return material;
    }

    private static bool IsCanonicalGuid(string value) =>
        Guid.TryParseExact(value, "D", out Guid parsed) &&
        string.Equals(parsed.ToString("D"), value, StringComparison.Ordinal);
}
