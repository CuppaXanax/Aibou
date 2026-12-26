using Aibou.Rendering.Materials;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aibou.Rendering.PostProcess;

/// <summary>A reusable set of scene-wide and programmable post-process settings.</summary>
public sealed class PostProcessProfile
{
    private readonly List<PostProcessMaterialEntry> _materials = new(8);

    /// <summary>Initializes a profile with neutral rendering defaults.</summary>
    [JsonConstructor]
    public PostProcessProfile(string name = "Default")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Exposure = 1.15f;
        Tonemap = TonemapMode.Aces;
        TonemapSettings = TonemapSettings.Default;
        BloomIntensity = 0.25f;
        BloomThreshold = 1f;
        VignetteIntensity = 0.35f;
        VignetteSmoothness = 0.5f;
        TaaHistoryWeight = 0.9f;
        TaaSharpening = 0.15f;
        DofFocusDistance = 10f;
        DofFocalRange = 6f;
        DofMaxBlurRadius = 8f;
        BokehIntensity = 0.15f;
        BokehThreshold = 0f;
        BokehBladeCount = 0;
        BokehAnamorphicRatio = 1f;
        BokehRotationRadians = 0f;
    }

    /// <summary>Gets the profile name.</summary>
    public string Name { get; private set; }
    /// <summary>Gets or sets the exposure multiplier.</summary>
    public float Exposure { get; set; }
    /// <summary>Gets or sets the tone-mapping operator.</summary>
    public TonemapMode Tonemap { get; set; }
    /// <summary>Gets or sets parametric tone-mapping controls.</summary>
    public TonemapSettings TonemapSettings { get; set; }
    /// <summary>Gets or sets bloom intensity.</summary>
    public float BloomIntensity { get; set; }
    /// <summary>Gets or sets the bloom threshold.</summary>
    public float BloomThreshold { get; set; }
    /// <summary>Gets or sets vignette intensity.</summary>
    public float VignetteIntensity { get; set; }
    /// <summary>Gets or sets vignette transition smoothness.</summary>
    public float VignetteSmoothness { get; set; }
    /// <summary>Animated sensor grain intensity in the range [0, 1].</summary>
    public float FilmGrainIntensity { get; set; }
    /// <summary>Chromatic fringe amount in pixels at the screen edge.</summary>
    public float ChromaticAberration { get; set; }
    /// <summary>Radial lens distortion in normalized screen coordinates.</summary>
    public float LensDistortion { get; set; }
    /// <summary>Intensity of the screen-space lens flare.</summary>
    public float LensFlareIntensity { get; set; }
    /// <summary>Blend of the optional lens-dirt texture over lens flare.</summary>
    public float LensDirtIntensity { get; set; }
    /// <summary>Gets or sets the temporal anti-aliasing history blend weight.</summary>
    public float TaaHistoryWeight { get; set; }
    /// <summary>Gets or sets temporal resolve sharpening.</summary>
    public float TaaSharpening { get; set; }
    /// <summary>Gets or sets the depth-of-field focus plane distance in world units.</summary>
    public float DofFocusDistance { get; set; }
    /// <summary>Gets or sets the depth-of-field focal range half-width in world units.</summary>
    public float DofFocalRange { get; set; }
    /// <summary>Gets or sets the maximum depth-of-field bokeh disk radius in pixels.</summary>
    public float DofMaxBlurRadius { get; set; }
    /// <summary>Gets or sets highlight emphasis in the bokeh gather.</summary>
    public float BokehIntensity { get; set; }
    /// <summary>Gets or sets the luminance threshold for bokeh highlight emphasis.</summary>
    public float BokehThreshold { get; set; }
    /// <summary>Gets or sets the aperture blade count; zero produces a circular aperture.</summary>
    public int BokehBladeCount { get; set; }
    /// <summary>Gets or sets the horizontal-to-vertical aperture aspect ratio.</summary>
    public float BokehAnamorphicRatio { get; set; }
    /// <summary>Gets or sets the aperture rotation in radians.</summary>
    public float BokehRotationRadians { get; set; }
    /// <summary>Gets the profile's material entries.</summary>
    [JsonIgnore]
    public IReadOnlyList<PostProcessMaterialEntry> Materials => _materials;

    /// <summary>Adds a material entry.</summary>
    public void AddMaterial(MaterialInstance material, PostProcessStage stage,
        bool enabled = true, float weight = 1f) =>
        _materials.Add(new PostProcessMaterialEntry(material, stage, enabled, weight));

    /// <summary>Removes all material entries.</summary>
    public void ClearMaterials() => _materials.Clear();

    /// <summary>Copies this profile's settings and materials to a render scene.</summary>
    public void ApplyTo(RenderScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        scene.PostProcessProfile = this;
        scene.Exposure = Exposure;
        scene.Tonemap = Tonemap;
        scene.TonemapSettings = TonemapSettings;
        scene.BloomIntensity = BloomIntensity;
        scene.BloomThreshold = BloomThreshold;
        scene.VignetteStrength = VignetteIntensity;
        scene.FilmGrainIntensity = FilmGrainIntensity;
        scene.ChromaticAberration = ChromaticAberration;
        scene.LensDistortion = LensDistortion;
        scene.LensFlareIntensity = LensFlareIntensity;
        scene.LensDirtIntensity = LensDirtIntensity;
        scene.PostProcessMaterials.Clear();
        for (int i = 0; i < _materials.Count; i++)
        {
            scene.PostProcessMaterials.Add(_materials[i]);
        }
    }

    /// <summary>Blends this profile toward <paramref name="other"/> and writes the result to <paramref name="destination"/>.</summary>
    public void BlendInto(PostProcessProfile destination, PostProcessProfile other, float weight)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(other);
        float t = Math.Clamp(weight, 0f, 1f);
        float inverse = 1f - t;
        float exposure = float.Lerp(Exposure, other.Exposure, t);
        float bloomIntensity = float.Lerp(BloomIntensity, other.BloomIntensity, t);
        float bloomThreshold = float.Lerp(BloomThreshold, other.BloomThreshold, t);
        float vignetteIntensity = float.Lerp(VignetteIntensity, other.VignetteIntensity, t);
        float vignetteSmoothness = float.Lerp(VignetteSmoothness, other.VignetteSmoothness, t);
        float filmGrain = float.Lerp(FilmGrainIntensity, other.FilmGrainIntensity, t);
        float chromaticAberration = float.Lerp(ChromaticAberration, other.ChromaticAberration, t);
        float lensDistortion = float.Lerp(LensDistortion, other.LensDistortion, t);
        float lensFlare = float.Lerp(LensFlareIntensity, other.LensFlareIntensity, t);
        float lensDirt = float.Lerp(LensDirtIntensity, other.LensDirtIntensity, t);
        float taaHistoryWeight = float.Lerp(TaaHistoryWeight, other.TaaHistoryWeight, t);
        float taaSharpening = float.Lerp(TaaSharpening, other.TaaSharpening, t);
        float dofFocusDistance = float.Lerp(DofFocusDistance, other.DofFocusDistance, t);
        float dofFocalRange = float.Lerp(DofFocalRange, other.DofFocalRange, t);
        float dofMaxBlurRadius = float.Lerp(DofMaxBlurRadius, other.DofMaxBlurRadius, t);
        float bokehIntensity = float.Lerp(BokehIntensity, other.BokehIntensity, t);
        float bokehThreshold = float.Lerp(BokehThreshold, other.BokehThreshold, t);
        int bokehBladeCount = t < 0.5f ? BokehBladeCount : other.BokehBladeCount;
        float bokehAnamorphicRatio = float.Lerp(BokehAnamorphicRatio, other.BokehAnamorphicRatio, t);
        float bokehRotationRadians = float.Lerp(BokehRotationRadians, other.BokehRotationRadians, t);
        TonemapSettings sourceSettings = TonemapSettings;
        TonemapSettings otherSettings = other.TonemapSettings;
        TonemapSettings settings = TonemapSettings.Lerp(in sourceSettings, in otherSettings, t);
        TonemapMode tonemap = t < 0.5f ? Tonemap : other.Tonemap;

        destination.Exposure = exposure;
        destination.BloomIntensity = bloomIntensity;
        destination.BloomThreshold = bloomThreshold;
        destination.VignetteIntensity = vignetteIntensity;
        destination.VignetteSmoothness = vignetteSmoothness;
        destination.FilmGrainIntensity = filmGrain;
        destination.ChromaticAberration = chromaticAberration;
        destination.LensDistortion = lensDistortion;
        destination.LensFlareIntensity = lensFlare;
        destination.LensDirtIntensity = lensDirt;
        destination.TaaHistoryWeight = taaHistoryWeight;
        destination.TaaSharpening = taaSharpening;
        destination.DofFocusDistance = dofFocusDistance;
        destination.DofFocalRange = dofFocalRange;
        destination.DofMaxBlurRadius = dofMaxBlurRadius;
        destination.BokehIntensity = bokehIntensity;
        destination.BokehThreshold = bokehThreshold;
        destination.BokehBladeCount = bokehBladeCount;
        destination.BokehAnamorphicRatio = bokehAnamorphicRatio;
        destination.BokehRotationRadians = bokehRotationRadians;
        destination.TonemapSettings = settings;
        destination.Tonemap = tonemap;

        if (ReferenceEquals(destination, this))
        {
            if (!ReferenceEquals(other, this))
            {
                for (int i = 0; i < _materials.Count; i++)
                {
                    _materials[i] = _materials[i].WithWeight(_materials[i].Weight * inverse);
                }

                for (int i = 0; i < other._materials.Count; i++)
                {
                    PostProcessMaterialEntry entry = other._materials[i];
                    destination._materials.Add(entry.WithWeight(entry.Weight * t));
                }
            }
            return;
        }

        destination._materials.Clear();
        for (int i = 0; i < _materials.Count; i++)
        {
            PostProcessMaterialEntry entry = _materials[i];
            destination._materials.Add(entry.WithWeight(entry.Weight * inverse));
        }
        for (int i = 0; i < other._materials.Count; i++)
        {
            PostProcessMaterialEntry entry = other._materials[i];
            destination._materials.Add(entry.WithWeight(entry.Weight * t));
        }
    }

    /// <summary>Serializes editable profile values as JSON. Runtime material references are intentionally excluded.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, PostProcessProfileJsonContext.Default.PostProcessProfile);

    /// <summary>Loads an editable profile from JSON.</summary>
    public static PostProcessProfile FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize(json, PostProcessProfileJsonContext.Default.PostProcessProfile)
            ?? throw new JsonException("The post-process profile JSON did not contain a profile.");
    }

    /// <summary>Creates a vivid, high-key Nintendo-style candy look.</summary>
    public static PostProcessProfile CreateNintendo() => new("Nintendo")
    {
        Exposure = 0.95f,
        Tonemap = TonemapMode.NprGraphic,
        BloomIntensity = 0.08f,
        BloomThreshold = 1.6f,
        TonemapSettings = new TonemapSettings { Saturation = 1.18f, Contrast = 1.06f }
    };

    /// <summary>Creates a clean, saturated animation look.</summary>
    public static PostProcessProfile CreateAnime() => new("Anime")
    {
        Exposure = 1f,
        Tonemap = TonemapMode.NprGraphic,
        BloomIntensity = 0.1f,
        BloomThreshold = 1.5f,
        TonemapSettings = new TonemapSettings { Saturation = 1.12f, Contrast = 1.08f }
    };

    /// <summary>Creates a restrained cinematic look.</summary>
    public static PostProcessProfile CreateCinematic() => new("Cinematic")
    {
        Exposure = 0.9f,
        Tonemap = TonemapMode.Aces,
        BloomIntensity = 0.16f,
        BloomThreshold = 1.25f,
        VignetteIntensity = 0.42f,
        TonemapSettings = new TonemapSettings { Saturation = 0.92f, Contrast = 1.12f, Tint = new(1f, 0.97f, 0.94f) }
    };

    /// <summary>Creates a neutral AgX studio look.</summary>
    public static PostProcessProfile CreateAgXStudio() => new("AgX Studio")
    {
        Exposure = 1f,
        Tonemap = TonemapMode.AgX,
        BloomIntensity = 0.08f,
        BloomThreshold = 1.8f,
        VignetteIntensity = 0.12f,
        TonemapSettings = TonemapSettings.Default
    };

    /// <summary>Creates a low-key horror look.</summary>
    public static PostProcessProfile CreateHorror() => new("Horror")
    {
        Exposure = 0.72f,
        Tonemap = TonemapMode.FilmicParametric,
        BloomIntensity = 0.025f,
        BloomThreshold = 2f,
        VignetteIntensity = 0.7f,
        TonemapSettings = new TonemapSettings { Saturation = 0.62f, Contrast = 1.24f, Tint = new(0.9f, 1f, 0.88f) }
    };

    /// <summary>Creates a soft, luminous dream look.</summary>
    public static PostProcessProfile CreateDream() => new("Dream")
    {
        Exposure = 1.05f,
        Tonemap = TonemapMode.AgX,
        BloomIntensity = 0.32f,
        BloomThreshold = 1.25f,
        VignetteIntensity = 0.08f,
        TonemapSettings = new TonemapSettings { Saturation = 1.08f, Contrast = 0.9f, Tint = new(1f, 0.97f, 1.04f) }
    };
}
