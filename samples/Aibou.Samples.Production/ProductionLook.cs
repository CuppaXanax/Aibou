using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rhi;

namespace Aibou.Samples.Production;

/// <summary>Which presentation the lookdev renders use.</summary>
internal enum LookdevLook
{
    /// <summary>The original lookdev presentation: ACES, vignette, fill light and the authored materials.</summary>
    Authored,

    /// <summary>
    /// The opt-in commissioned-short presentation: linear-light supersampling, a neutral display transform, one consistent
    /// key, pixel-stable outlines and art-directed cel materials.
    /// </summary>
    Production
}

/// <summary>The art-direction group a material name falls into.</summary>
internal enum ArtGroup
{
    Default,
    Face,
    Eyes
}

/// <summary>
/// Scene and material art direction for <see cref="LookdevLook.Production"/>. Every setter writes an absolute value, so
/// it can be reapplied after a profile override re-resolves a derived material without drifting.
/// </summary>
internal static class ProductionLook
{
    /// <summary>The vertical field of view; a longer lens flattens the face the way anime keys are drawn.</summary>
    public const float FieldOfViewRadians = 30f * MathF.PI / 180f;

    /// <summary>Spatial jitter samples per output pixel when <c>--spatial</c> is not given.</summary>
    public const int DefaultSpatialSamples = 4;

    /// <summary>Render scale when <c>--scale</c> is not given.</summary>
    public const int DefaultScale = 3;

    /// <summary>Changed-pixel fraction below which an A/B is reported as a no-op.</summary>
    public const double NoOpChangedFraction = 0.005;

    // Matched against lower-cased material names. PMX models are commonly authored in Chinese or Japanese.
    private static readonly string[] EyeKeywords = ["目", "眼", "瞳", "eye", "iris", "pupil", "mouth", "口", "牙", "齿", "舌", "teeth", "tongue"];
    private static readonly string[] FaceKeywords = ["颜", "顔", "脸", "face", "skin", "肌"];

    /// <summary>Key, side (terminator) and back light directions, all at intensity π so a fully lit texel shows its albedo.</summary>
    public static readonly (string Name, Vector3 Direction, float Intensity)[] Lights =
    [
        // The hero camera sits to the model's left (+X); a high key from the camera side puts the terminator on the far
        // cheek so most of the face reads lit, as in a broad-lit anime key frame.
        ("key", new Vector3(-.35f, -.6f, -.72f), MathF.PI),
        ("side", new Vector3(-1f, -.2f, .05f), MathF.PI),
        // The avatar faces +Z, so a light travelling toward +Z rims the silhouette.
        ("back", new Vector3(.3f, -.35f, .9f), MathF.PI)
    ];

    public static ArtGroup Classify(string materialName)
    {
        string name = materialName.ToLowerInvariant();
        if (EyeKeywords.Any(k => name.Contains(k, StringComparison.Ordinal)))
        {
            return ArtGroup.Eyes;
        }

        return FaceKeywords.Any(k => name.Contains(k, StringComparison.Ordinal)) ? ArtGroup.Face : ArtGroup.Default;
    }

    /// <summary>Switches the scene to a neutral display transform: exposure 1, no tonemap curve, no vignette, no fills.</summary>
    public static void ApplyScene(RenderScene scene)
    {
        scene.Tonemap = TonemapMode.None;
        scene.Exposure = 1f;
        scene.VignetteStrength = 0f;
        scene.PointLightCount = 0;
        scene.SunLight.Color = Vector3.One;
        scene.Camera.FovYRadians = FieldOfViewRadians;
    }

    // Lift dark fabric toward indigo without raising black ink or tinting lit skin and fur.
    public static RhiTextureHandle CreateShadowGrade(IRhiDevice device)
    {
        byte[] strip = new byte[256 * 16 * 4];
        for (int i = 0; i < strip.Length / 4; i++)
        {
            var color = new Vector3(i % 16, i / 256, i / 16 % 16) / 15f;
            float value = MathF.Max(color.X, MathF.Max(color.Y, color.Z));
            float lift = MathF.Min(value * 8f, 1f) * MathF.Max(0f, 1f - value * 2f);
            color += new Vector3(.075f, .09f, .16f) * lift;
            strip[i * 4] = (byte)MathF.Round(color.X * 255f);
            strip[i * 4 + 1] = (byte)MathF.Round(color.Y * 255f);
            strip[i * 4 + 2] = (byte)MathF.Round(color.Z * 255f);
            strip[i * 4 + 3] = 255;
        }

        var lut = device.CreateTexture(new RhiTextureDesc(
            256, 16, RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst));
        device.UploadTexture2D(lut, strip, 256, 16);
        return lut;
    }

    /// <summary>Art-directs one material instance.</summary>
    /// <param name="instance">The resolved source or profile-derived instance.</param>
    /// <param name="group">The art group of its material.</param>
    /// <param name="renderScale">Render pixels per output pixel; outline floors are specified in output pixels.</param>
    public static void Direct(MaterialInstance instance, ArtGroup group, int renderScale)
    {
        if (group == ArtGroup.Eyes)
        {
            // Ink rings around irises and mouths read as noise at portrait size.
            instance.OutlineWidth = 0f;
            instance.OutlineMinPixelWidth = 0f;
        }
        else
        {
            instance.OutlineMinPixelWidth = (group == ArtGroup.Face ? .6f : 1.25f) * renderScale;
        }

        if (!string.Equals(instance.Template.Name, "Aibou/MToon", StringComparison.Ordinal))
        {
            return;
        }

        instance.ThresholdShadows = true;
        instance.ToonLocalLights = true;
        (Vector3 shade, float shift, float toony, Vector3 rim) = group switch
        {
            // Warm skin shadow with the terminator pushed back so the lit side dominates the face.
            ArtGroup.Face => (new Vector3(.92f, .74f, .72f), -.3f, .92f, Vector3.Zero),
            ArtGroup.Eyes => (new Vector3(.85f, .82f, .9f), -.5f, .9f, Vector3.Zero),
            // Cool, slightly violet ambient shadow and a faint sky rim for clothing and hair.
            _ => (new Vector3(.72f, .75f, .88f), 0f, .95f, new Vector3(.16f, .18f, .22f))
        };
        SetColor(instance, "shadeColor", shade, instance.Params.ShadeColor.W);
        SetColor(instance, "rimColor", rim, instance.Params.RimColor.W);
        SetScalar(instance, "shadeShift", shift);
        SetScalar(instance, "toony", toony);
        SetScalar(instance, "rimPower", 4f);
    }

    private static void SetColor(MaterialInstance instance, string name, Vector3 rgb, float preservedW)
    {
        // W carries a packed custom scalar; keep it.
        if (instance.Template.TryGetParameterId(name, out MaterialParamId id))
        {
            instance.SetColor(id, new Vector4(rgb, preservedW));
        }
    }

    private static void SetScalar(MaterialInstance instance, string name, float value)
    {
        if (instance.Template.TryGetParameterId(name, out MaterialParamId id))
        {
            instance.SetScalar(id, value);
        }
    }
}
