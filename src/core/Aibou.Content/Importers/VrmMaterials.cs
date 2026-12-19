using System.Numerics;
using System.Text.Json;
using Aibou.Content.Assets;
using static Aibou.Content.Assets.MaterialParameterNames;

namespace Aibou.Content.Importers;

internal sealed partial class VrmBindings
{
    private void ConvertMaterials(IReadOnlyDictionary<int, int> textures)
    {
        var legacy = Items(_vrm, "materialProperties").ToArray();
        int index = 0;
        foreach (var source in Items(_root, "materials"))
        {
            var material = _package.Materials[index];
            var slots = _package.MaterialTextureIndices[index];
            var mtoon = Get(Get(source, "extensions"), "VRMC_materials_mtoon");
            var mainTexture = Get(Get(source, "pbrMetallicRoughness"), "baseColorTexture");
            var transform = Get(Get(mainTexture, "extensions"), "KHR_texture_transform");
            if (transform.ValueKind == JsonValueKind.Object)
            {
                Vector2 scale = Pair(Get(transform, "scale"), Vector2.One);
                Vector2 offset = Pair(Get(transform, "offset"), Vector2.Zero);
                material.SetVector("textureTransform", new(scale, offset.X, offset.Y));
                material.SetScalar("textureRotation", Number(transform, "rotation"));
            }
            void Bind(string slot, int texture)
            {
                if (textures.TryGetValue(texture, out int resolved))
                {
                    slots[slot] = resolved;
                }
            }
            if (mtoon.ValueKind == JsonValueKind.Object)
            {
                foreach (var field in Fields(mtoon))
                {
                    if (field.Name.EndsWith("Texture", StringComparison.Ordinal))
                    {
                        Bind(field.Name == "shadeMultiplyTexture" ? ShadeColor : field.Name[..^7], Index(field.Value, "index"));
                    }
                    else if (field.Name is "renderQueueOffsetNumber" or "giEqualizationFactor" or
                        "parametricRimLiftFactor" or "rimLightingMixFactor" or "outlineLightingMixFactor" or
                        "uvAnimationScrollXSpeedFactor" or "uvAnimationScrollYSpeedFactor" or "uvAnimationRotationSpeedFactor")
                    {
                        material.SetScalar(field.Name, field.Value.GetSingle());
                    }
                }
                material.SetScalar("transparentWithZWrite", Get(mtoon, "transparentWithZWrite").ValueKind == JsonValueKind.True ? 1 : 0);
                material.SetScalar("outlineWidthMode", Text(mtoon, "outlineWidthMode") switch
                {
                    "worldCoordinates" => 1,
                    "screenCoordinates" => 2,
                    _ => 0
                });
                material.SetScalar("shadingShiftTextureScale", Number(Get(mtoon, "shadingShiftTexture"), "scale", 1));
                material.SetVector("matcapColor", new Vector4(Vector(Get(mtoon, "matcapFactor"), Vector3.One), 1));
            }
            if (_legacy && index < legacy.Length && Text(legacy[index], "shader") == "VRM/MToon")
            {
                var properties = legacy[index];
                var floats = Get(properties, "floatProperties");
                // Source property names are not shader parameters. Share slots with MToon 1 materials.
                material.SetScalar("parametricRimLiftFactor", Number(floats, "_RimLift"));
                material.SetScalar("rimLightingMixFactor", Number(floats, "_RimLightingMix"));
                material.SetScalar("outlineLightingMixFactor", Number(floats, "_OutlineLightingMix"));
                material.SetScalar("uvAnimationScrollXSpeedFactor", Number(floats, "_UvAnimScrollX"));
                material.SetScalar("uvAnimationScrollYSpeedFactor", -Number(floats, "_UvAnimScrollY"));
                material.SetScalar("uvAnimationRotationSpeedFactor", -Number(floats, "_UvAnimRotation"));
                foreach (var field in Fields(Get(properties, "vectorProperties")))
                {
                    if (field.Name == "_MainTex")
                    {
                        Vector4 st = Color(field.Value);
                        material.SetVector("textureTransform", new(st.X, st.Y, st.Z, 1 - st.Y - st.W));
                    }
                    else
                    {
                        material.SetVector(ColorParameter(field.Name), Color(field.Value));
                    }
                }
                foreach (var field in Fields(Get(properties, "textureProperties")))
                {
                    Bind(field.Name switch
                    {
                        "_MainTex" => BaseColor,
                        "_ShadeTexture" => ShadeColor,
                        "_BumpMap" => Normal,
                        "_EmissionMap" => Emissive,
                        "_SphereAdd" => "matcap",
                        "_RimTexture" => "rimMultiply",
                        "_OutlineWidthTexture" => OutlineWidth,
                        "_UvAnimMaskTexture" => "uvAnimationMask",
                        _ => field.Name
                    }, field.Value.GetInt32());
                }
                float shift = Number(floats, "_ShadeShift");
                float toony = Number(floats, "_ShadeToony", 0.9f);
                // Preserve the legacy ramp's lit and shaded endpoints in MToon 1 space.
                float lit = 1 + (shift - 1) * toony;
                material.SetScalar(Toony, Math.Clamp(1 - (lit - shift) * 0.5f, 0, 1));
                material.SetScalar(ShadeShift, Math.Clamp(-(lit + shift) * 0.5f, -1, 1));
                material.SetScalar(RimPower, Number(floats, "_RimFresnelPower", 1));
                material.SetScalar(NormalScale, Number(floats, "_BumpScale", 1));
                float outlineMode = Number(floats, "_OutlineWidthMode");
                material.SetScalar("outlineWidthMode", outlineMode);
                material.SetScalar(OutlineWidth, outlineMode == 0 ? 0 : Number(floats, "_OutlineWidth") * (outlineMode == 2 ? 0.005f : 0.01f));
                float cull = Number(floats, "_CullMode", 2);
                float blend = Number(floats, "_BlendMode");
                material.SetScalar("transparentWithZWrite", blend == 3 ? 1 : 0);
                _package.Materials[index] = new AibouMaterial
                {
                    Name = Text(properties, "name", material.Name),
                    ShadingModel = MaterialShadingModel.MToon,
                    DoubleSided = cull == 0,
                    CullMode = cull switch { 0 => MaterialCullMode.None, 1 => MaterialCullMode.Front, _ => MaterialCullMode.Back },
                    BlendMode = blend >= 2 ? MaterialBlendMode.AlphaBlend : material.BlendMode,
                    AlphaCutoff = blend == 1 ? Number(floats, "_Cutoff", 0.5f) : material.AlphaCutoff,
                    Vectors = material.Vectors,
                    Scalars = material.Scalars,
                    Textures = material.Textures
                };
            }
            index++;
        }
    }
}
