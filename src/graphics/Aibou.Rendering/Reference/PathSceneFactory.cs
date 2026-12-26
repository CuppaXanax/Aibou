using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Rays;

namespace Aibou.Rendering.Reference;

/// <summary>Builds reference path-tracing scenes from ray snapshots and renderer lights.</summary>
public static class PathSceneFactory
{
    /// <summary>Converts an extracted snapshot and its stock materials into a reference path scene.</summary>
    public static PathScene FromSnapshot(
        RaySceneSnapshot snapshot,
        IContentManager content,
        ReadOnlySpan<AreaLight> lights,
        Vector3 environment)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(content);

        if (!snapshot.UnsupportedInstances.IsEmpty)
        {
            RaySceneUnsupportedInstance unsupported = snapshot.UnsupportedInstances[0];
            throw new NotSupportedException(
                $"Ray snapshot contains unsupported instance {unsupported.InstanceId} ({unsupported.Reason}).");
        }

        ReadOnlySpan<RayTriangle> triangles = snapshot.Triangles;
        var materialsById = new Dictionary<uint, PathMaterial>();
        foreach (ref readonly RayTriangle triangle in triangles)
        {
            triangle.Validate();
            if (triangle.Surface.Texture is not null)
            {
                throw new NotSupportedException(
                    $"Path scenes do not support textures (material {triangle.Surface.MaterialId}).");
            }
            if (triangle.Surface.Alpha != 1f || triangle.Surface.AlphaCutoff != 0f)
            {
                throw new NotSupportedException(
                    $"Path scenes do not support alpha coverage (material {triangle.Surface.MaterialId}).");
            }

            uint materialId = triangle.Surface.MaterialId;
            if (materialsById.ContainsKey(materialId))
            {
                continue;
            }
            if (materialId == 0)
            {
                throw new InvalidDataException("Ray triangles must reference a nonzero material ID.");
            }

            var handle = snapshot.MaterialHandle(materialId);
            if (!content.TryGetMaterial(handle, out AibouMaterial? material) || material is null)
            {
                throw new InvalidOperationException(
                    $"Could not resolve ray material ID {materialId} from the content manager.");
            }

            materialsById.Add(materialId, ConvertMaterial(materialId, material));
        }

        PathMaterial[] materials = materialsById.Values.ToArray();
        return Create(triangles, materials, lights, environment);
    }

    /// <summary>Builds a path scene and represents rectangular area lights as emissive geometry.</summary>
    public static PathScene Create(
        ReadOnlySpan<RayTriangle> triangles,
        ReadOnlySpan<PathMaterial> materials,
        ReadOnlySpan<AreaLight> lights,
        Vector3 environment)
    {
        ValidateEnvironment(environment);

        int lightTriangleCount = checked(lights.Length * 2);
        var allTriangles = new RayTriangle[checked(triangles.Length + lightTriangleCount)];
        triangles.CopyTo(allTriangles);

        var allMaterials = new PathMaterial[checked(materials.Length + lights.Length)];
        materials.CopyTo(allMaterials);

        var usedMaterialIds = new HashSet<uint>();
        foreach (PathMaterial material in materials)
        {
            usedMaterialIds.Add(material.MaterialId);
        }
        var usedInstanceIds = new HashSet<uint>();
        foreach (RayTriangle triangle in triangles)
        {
            usedMaterialIds.Add(triangle.Surface.MaterialId);
            usedInstanceIds.Add(triangle.InstanceId);
        }

        uint nextMaterialId = 1;
        uint nextInstanceId = 1;
        int triangleIndex = triangles.Length;
        int materialIndex = materials.Length;
        for (int i = 0; i < lights.Length; i++)
        {
            AreaLight light = lights[i];
            if (light.LightLinkMask != 0)
            {
                throw new NotSupportedException("Reference emitters do not support receiver linking.");
            }

            if (light.Shape != AreaLightShape.Rectangle)
            {
                throw new NotSupportedException(
                    $"Path scenes only support rectangular area lights; light {i} uses {light.Shape}.");
            }

            Vector3 chromaticity = light.ValidateAndGetColor();
            Vector3 emission = chromaticity * light.RadianceNits;
            ValidateFiniteNonNegative(emission, $"Area light {i} emission");

            uint materialId = NextUnusedId(usedMaterialIds, ref nextMaterialId);
            uint instanceId = NextUnusedId(usedInstanceIds, ref nextInstanceId);
            allMaterials[materialIndex++] = new PathMaterial(
                materialId,
                Vector3.Zero,
                Emission: emission);

            AddRectangleTriangles(
                allTriangles,
                ref triangleIndex,
                light,
                materialId,
                instanceId);
        }

        return new PathScene(allTriangles, allMaterials, environment);
    }

    private static PathMaterial ConvertMaterial(uint materialId, AibouMaterial material)
    {
        if (material.ShadingModel != MaterialShadingModel.PbrMetallicRoughness ||
            material.ShaderSurfaceContractId.HasValue ||
            material.ShaderSurfaceId.HasValue ||
            material.FeatureOverrides is { Length: > 0 } ||
            (material.ShaderTemplate is not null &&
             !string.Equals(material.ShaderTemplate, "Aibou/Standard", StringComparison.OrdinalIgnoreCase)))
        {
            throw new NotSupportedException($"Material {materialId} does not use the stock linear PBR shader.");
        }
        if (material.Textures.Count != 0)
        {
            throw new NotSupportedException($"Path scenes do not support textures (material {materialId}).");
        }

        foreach (string key in material.Vectors.Keys)
        {
            if (!IsSupportedVectorParameter(key))
            {
                throw new NotSupportedException($"Path scenes do not support material vector '{key}' (material {materialId}).");
            }
        }
        foreach (string key in material.Scalars.Keys)
        {
            if (!IsSupportedScalarParameter(key))
            {
                throw new NotSupportedException($"Path scenes do not support material scalar '{key}' (material {materialId}).");
            }
        }

        Vector4 baseColor = material.GetVector(MaterialParameterNames.BaseColor, Vector4.One);
        Vector3 baseRgb = new(baseColor.X, baseColor.Y, baseColor.Z);
        Vector4 emissive = material.GetVector(MaterialParameterNames.Emissive);
        float emissiveStrength = material.GetScalar(MaterialParameterNames.EmissiveStrength, 1f);
        Vector3 emission = new Vector3(emissive.X, emissive.Y, emissive.Z) * emissiveStrength;
        float metallic = material.GetScalar(MaterialParameterNames.Metallic);
        float roughness = material.GetScalar(MaterialParameterNames.Roughness, 0.8f);

        ValidateFiniteNonNegative(baseRgb, $"Material {materialId} base color");
        ValidateFiniteNonNegative(emission, $"Material {materialId} emission");
        if (!float.IsFinite(metallic) || metallic is < 0f or > 1f)
        {
            throw new InvalidDataException($"Material {materialId} metallic must be finite and in [0, 1].");
        }
        if (!float.IsFinite(roughness) || roughness is < 0.04f or > 1f)
        {
            throw new InvalidDataException($"Material {materialId} roughness must be finite and in [0.04, 1].");
        }
        if (!float.IsFinite(emissiveStrength) || emissiveStrength < 0f)
        {
            throw new InvalidDataException($"Material {materialId} emissive strength must be finite and non-negative.");
        }

        CharacterSurfaceTransportDescriptor descriptor = CharacterSurfaceTransportDescriptor.FromMaterial(material);
        float pathRoughness = descriptor.Kind == CharacterSurfaceKind.Standard ? roughness : MathF.Max(roughness, 0.1f);
        return new PathMaterial(materialId, baseRgb, metallic, pathRoughness, emission)
        {
            CharacterSurface = descriptor.Kind == CharacterSurfaceKind.Standard ? null : descriptor
        };
    }

    private static bool IsSupportedVectorParameter(string key) =>
        string.Equals(key, MaterialParameterNames.PhysicalAbsorption, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.BaseColor, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.Emissive, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.SkinDiffusionRadius, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.SkinScatterColor, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.EyeIrisColor, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.HairSecondaryTint, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.FabricSheenColor, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.CharacterRimColor, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.CharacterShadowTint, StringComparison.OrdinalIgnoreCase);

    private static bool IsSupportedScalarParameter(string key) =>
        string.Equals(key, MaterialParameterNames.PhysicalCoat, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PhysicalCoatRoughness, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PhysicalCoatIor, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PhysicalRotation, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PhysicalAnisotropy, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PhysicalSheen, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PhysicalTransmission, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PhysicalIridescence, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PhysicalFilmIor, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.Metallic, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.Roughness, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.EmissiveStrength, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PrincipledMode, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PrincipledWeight, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PrincipledThickness, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.PrincipledFilmNm, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.SkinProfile, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.SkinDualLobeRoughness, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.SkinDualLobeWeight, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.SkinTransmission, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.EyeCorneaIor, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.EyeIrisDepth, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.EyeLimbusDarkening, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.EyeCorneaRoughness, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.HairCuticleShift, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.HairTransmission, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.HairSelfShadowStrength, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.HairLongitudinalRoughness, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.HairAzimuthalRoughness, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.FabricSheenRoughness, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.FabricSubsurfaceWrap, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.FabricTransmission, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.CharacterBacklightBoost, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, MaterialParameterNames.CharacterIndirectScale, StringComparison.OrdinalIgnoreCase);

    private static void AddRectangleTriangles(
        RayTriangle[] destination,
        ref int offset,
        in AreaLight light,
        uint materialId,
        uint instanceId)
    {
        light.Validate();
        Quaternion orientation = Quaternion.Normalize(light.Orientation);
        Vector3 halfWidth = Vector3.Transform(new Vector3(light.WidthMeters * 0.5f, 0f, 0f), orientation);
        Vector3 halfHeight = Vector3.Transform(new Vector3(0f, light.HeightMeters * 0.5f, 0f), orientation);
        Vector3 normal = Vector3.Normalize(Vector3.Transform(Vector3.UnitZ, orientation));
        Vector3 tangent = Vector3.Normalize(Vector3.Transform(Vector3.UnitX, orientation));
        Vector3 bottomLeft = light.Position - halfWidth - halfHeight;
        Vector3 bottomRight = light.Position + halfWidth - halfHeight;
        Vector3 topRight = light.Position + halfWidth + halfHeight;
        Vector3 topLeft = light.Position - halfWidth + halfHeight;
        RaySurface surface = new(materialId, TwoSided: light.TwoSided);

        RayVertex a = CreateVertex(bottomLeft, normal, tangent, new Vector2(0f, 0f));
        RayVertex b = CreateVertex(bottomRight, normal, tangent, new Vector2(1f, 0f));
        RayVertex c = CreateVertex(topRight, normal, tangent, new Vector2(1f, 1f));
        RayVertex d = CreateVertex(topLeft, normal, tangent, new Vector2(0f, 1f));
        destination[offset++] = new RayTriangle(instanceId, 0, a, b, c, surface);
        destination[offset++] = new RayTriangle(instanceId, 1, a, c, d, surface);
    }

    private static RayVertex CreateVertex(Vector3 position, Vector3 normal, Vector3 tangent, Vector2 texCoord) =>
        new(position, normal, new Vector4(tangent, 1f), texCoord, Vector4.One);

    private static uint NextUnusedId(HashSet<uint> used, ref uint candidate)
    {
        if (candidate == 0)
        {
            throw new InvalidOperationException("No unused IDs remain for generated area-light geometry.");
        }

        while (used.Contains(candidate))
        {
            if (candidate == uint.MaxValue)
            {
                throw new InvalidOperationException("No unused IDs remain for generated area-light geometry.");
            }
            candidate = checked(candidate + 1);
        }

        uint result = candidate;
        used.Add(result);
        candidate = candidate == uint.MaxValue ? 0 : candidate + 1;
        return result;
    }

    private static void ValidateEnvironment(Vector3 environment) =>
        ValidateFiniteNonNegative(environment, "Environment");

    private static void ValidateFiniteNonNegative(Vector3 value, string name)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z) ||
            value.X < 0f || value.Y < 0f || value.Z < 0f)
        {
            throw new InvalidDataException($"{name} must contain finite, non-negative linear RGB values.");
        }
    }
}
