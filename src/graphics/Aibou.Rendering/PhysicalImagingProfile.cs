using System.Text.Json;

namespace Aibou.Rendering;

/// <summary>Serializable, reusable physical-imaging controls that can be applied to ordinary render scenes.</summary>
public sealed class PhysicalImagingProfile
{
    /// <summary>Creates a named profile.</summary>
    public PhysicalImagingProfile(string name = "Physical Imaging")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>Human-readable, stable profile name.</summary>
    public string Name { get; init; }
    /// <summary>Serializable camera, grading, diagnostic, and display controls.</summary>
    public PhysicalImagingSettings Settings { get; init; } = new();

    /// <summary>Applies a copy of this profile to a scene, keeping exposure history private to that scene.</summary>
    public void ApplyTo(RenderScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(Settings);
        Settings.ValidateForRendering();
        scene.Imaging = CloneSettings(Settings);
    }

    /// <summary>Serializes this profile for a project asset or packaged content bundle.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, PhysicalImagingJsonContext.Default.PhysicalImagingProfile);

    /// <summary>Loads and validates a profile asset.</summary>
    public static PhysicalImagingProfile FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        PhysicalImagingProfile profile = JsonSerializer.Deserialize(json, PhysicalImagingJsonContext.Default.PhysicalImagingProfile)
            ?? throw new JsonException("Physical imaging profile was empty.");
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.Name);
        ArgumentNullException.ThrowIfNull(profile.Settings);
        profile.Settings.ValidateForRendering();
        return profile;
    }

    /// <summary>Factory profile using the engine's SDR display transform and camera defaults.</summary>
    public static PhysicalImagingProfile CreateNeutralSdr() => new("Neutral SDR");

    /// <summary>Factory profile targeting calibrated HDR10 at a 203-nit paper white.</summary>
    public static PhysicalImagingProfile CreateHdr10(float peakLuminanceNits = 1000f) =>
        new("HDR10") { Settings = new PhysicalImagingSettings
        {
            OutputMode = PhysicalDisplayOutputMode.Hdr10Pq,
            DisplayCalibration = new PhysicalDisplayCalibration
            {
                PaperWhiteNits = 203f,
                PeakLuminanceNits = peakLuminanceNits,
                CalibrationId = "authored-hdr10"
            }
        } };

    /// <summary>Factory profile for linear Rec.709 scene data transformed through AgX.</summary>
    public static PhysicalImagingProfile CreateAgXStudio() =>
        new("AgX Studio") { Settings = new PhysicalImagingSettings { DisplayTransform = PhysicalDisplayTransform.AgX } };

    private static PhysicalImagingSettings CloneSettings(PhysicalImagingSettings settings)
    {
        string serialized = JsonSerializer.Serialize(settings, PhysicalImagingJsonContext.Default.PhysicalImagingSettings);
        return JsonSerializer.Deserialize(serialized, PhysicalImagingJsonContext.Default.PhysicalImagingSettings)
            ?? throw new JsonException("Unable to copy physical imaging settings.");
    }
}
