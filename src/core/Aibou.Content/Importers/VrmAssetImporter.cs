using System.Numerics;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Content.Materials;

namespace Aibou.Content.Importers;

/// <summary>
/// Imports VRM 0.x and VRM 1.0 (<c>.vrm</c>) character assets by composing <see cref="GltfAssetImporter"/>
/// with VRM-specific extension handling (<c>VRMC_vrm</c>, legacy <c>VRM</c>, and <c>VRMC_materials_mtoon</c>).
/// </summary>
public sealed class VrmAssetImporter : IAssetImporter
{
    private readonly GltfAssetImporter _gltfImporter;

    /// <summary>Disable simplification for close-up avatars that only need the original mesh and meshlets.</summary>
    public bool GenerateLods
    {
        get => _gltfImporter.GenerateLods;
        init => _gltfImporter.GenerateLods = value;
    }

    /// <summary>Initializes a new <see cref="VrmAssetImporter"/>.</summary>
    public VrmAssetImporter()
    {
        _gltfImporter = new GltfAssetImporter([new VrmGltfExtensionHandler()]);
    }

    /// <summary>Gets the importer name.</summary>
    public string Name => "VrmImporter";

    /// <summary>Returns <see langword="true"/> for <c>.vrm</c> asset URIs.</summary>
    public bool CanImport(string uri) =>
        uri.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase);

    /// <summary>Imports a VRM 0.x or VRM 1.0 asset stream into an <see cref="AibouModelPackage"/>.</summary>
    public Task<AibouModelPackage> ImportModelAsync(string uri, Stream stream, CancellationToken cancellationToken = default) =>
        _gltfImporter.ImportModelAsync(uri, stream, cancellationToken);

    private sealed class VrmGltfExtensionHandler : IGltfExtensionHandler
    {
        public bool ShouldRotateRoot180Y(JsonElement root) =>
            root.TryGetProperty("extensions", out JsonElement extensions) &&
            extensions.TryGetProperty("VRM", out _) &&
            !extensions.TryGetProperty("VRMC_vrm", out _);

        public AibouMaterial OnMaterialParsed(JsonElement materialElement, AibouMaterial material)
        {
            if (!materialElement.TryGetProperty("extensions", out JsonElement ext) ||
                !ext.TryGetProperty("VRMC_materials_mtoon", out JsonElement mtoon))
            {
                return material;
            }

            if (mtoon.TryGetProperty("shadeColorFactor", out JsonElement scf) && scf.GetArrayLength() >= 3)
            {
                material.Vectors[MaterialParameterNames.ShadeColor] = new Vector4(
                    scf[0].GetSingle(),
                    scf[1].GetSingle(),
                    scf[2].GetSingle(),
                    1f);
            }

            if (mtoon.TryGetProperty("shadingShiftFactor", out JsonElement ssf))
            {
                material.Scalars[MaterialParameterNames.ShadeShift] = ssf.GetSingle();
            }

            if (mtoon.TryGetProperty("shadingToonyFactor", out JsonElement stf))
            {
                material.Scalars[MaterialParameterNames.Toony] = stf.GetSingle();
            }

            if (mtoon.TryGetProperty("parametricRimColorFactor", out JsonElement rcf) && rcf.GetArrayLength() >= 3)
            {
                material.Vectors[MaterialParameterNames.RimColor] = new Vector4(
                    rcf[0].GetSingle(),
                    rcf[1].GetSingle(),
                    rcf[2].GetSingle(),
                    0f);
            }

            if (mtoon.TryGetProperty("parametricRimFresnelPowerFactor", out JsonElement rpf))
            {
                material.Scalars[MaterialParameterNames.RimPower] = rpf.GetSingle();
            }

            string? outlineMode = mtoon.TryGetProperty("outlineWidthMode", out JsonElement owm) ? owm.GetString() : null;
            if (mtoon.TryGetProperty("outlineColorFactor", out JsonElement ink) && ink.GetArrayLength() >= 3)
            {
                // W marks authored ink, including pure black, rather than the shader's shade-color fallback.
                material.Vectors[MaterialParameterNames.OutlineColor] = new Vector4(
                    ink[0].GetSingle(), ink[1].GetSingle(), ink[2].GetSingle(), 1f);
            }

            if (!string.Equals(outlineMode, "none", StringComparison.OrdinalIgnoreCase) &&
                mtoon.TryGetProperty("outlineWidthFactor", out JsonElement owf))
            {
                float rawWidth = owf.GetSingle();
                material.Scalars[MaterialParameterNames.OutlineWidth] = string.Equals(outlineMode, "screenCoordinates", StringComparison.OrdinalIgnoreCase)
                    ? rawWidth * 0.005f
                    : rawWidth;
            }

            return new AibouMaterial
            {
                Name = material.Name,
                ShadingModel = MaterialShadingModel.MToon,
                ShaderTemplate = material.ShaderTemplate,
                BlendMode = material.BlendMode,
                CullMode = material.CullMode,
                DoubleSided = material.DoubleSided,
                AlphaCutoff = material.AlphaCutoff,
                FeatureOverrides = material.FeatureOverrides,
                Vectors = material.Vectors,
                Scalars = material.Scalars,
                Textures = material.Textures,
            };
        }

        public void OnDocumentParsed(JsonElement root, AibouModelPackage package, IDictionary<int, string> humanoidBoneMap)
        {
            if (!root.TryGetProperty("extensions", out JsonElement extEl))
            {
                return;
            }

            // VRM 1.0 (VRMC_vrm)
            if (extEl.TryGetProperty("VRMC_vrm", out JsonElement vrmEl))
            {
                if (vrmEl.TryGetProperty("humanoid", out JsonElement humEl) &&
                    humEl.TryGetProperty("humanBones", out JsonElement bonesEl))
                {
                    foreach (JsonProperty prop in bonesEl.EnumerateObject())
                    {
                        if (prop.Value.TryGetProperty("node", out JsonElement nodeIdxEl))
                        {
                            humanoidBoneMap[nodeIdxEl.GetInt32()] = prop.Name;
                        }
                    }
                }

                if (vrmEl.TryGetProperty("expressions", out JsonElement exprEl) &&
                    exprEl.TryGetProperty("preset", out JsonElement presetEl))
                {
                    foreach (JsonProperty prop in presetEl.EnumerateObject())
                    {
                        if (prop.Value.TryGetProperty("morphTargetBinds", out JsonElement bindsEl) &&
                            bindsEl.GetArrayLength() > 0 &&
                            bindsEl[0].TryGetProperty("index", out JsonElement morphIdxEl))
                        {
                            package.ExpressionMorphMap[prop.Name] = morphIdxEl.GetInt32();
                        }
                    }
                }
            }

            // VRM 0.x (legacy VRM extension)
            if (ShouldRotateRoot180Y(root) &&
                extEl.TryGetProperty("VRM", out JsonElement vrm0El) &&
                vrm0El.TryGetProperty("humanoid", out JsonElement vrm0Humanoid) &&
                vrm0Humanoid.TryGetProperty("humanBones", out JsonElement vrm0Bones))
            {
                foreach (JsonElement bone in vrm0Bones.EnumerateArray())
                {
                    if (bone.TryGetProperty("node", out JsonElement node) &&
                        bone.TryGetProperty("bone", out JsonElement name))
                    {
                        humanoidBoneMap[node.GetInt32()] = name.GetString() ?? string.Empty;
                    }
                }
            }
        }
    }
}
