using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>Physical sky and participating media. Distances are in metres; world Y is up.</summary>
public sealed class AtmosphereSettings
{
    internal const int MaxVolumes = 16;

    /// <summary>Activates the pass if the renderer profile includes it.</summary>
    public bool Enabled { get; set; }
    /// <summary>Normal illuminance above the atmosphere, in lux.</summary>
    public float SolarLux { get; set; } = 120000f;
    /// <summary>Relative aerosol concentration.</summary>
    public float Aerosol { get; set; } = 1f;
    /// <summary>World Y at sea level.</summary>
    public float SeaLevel { get; set; }
    /// <summary>Extinction per metre below sea level for submerged cameras. Zero disables underwater optics.</summary>
    public float WaterExtinction { get; set; }
    /// <summary>Scene-linear RGB radiance approached at large underwater distances.</summary>
    public Vector3 WaterRadiance { get; set; } = new(0.012f, 0.12f, 0.18f);
    /// <summary>Night sky luminance floor.</summary>
    public float NightNits { get; set; } = 0.002f;
    /// <summary>Daytime irradiance multiplier used by the solar clock for the existing sky IBL.</summary>
    public float DayIblIntensity { get; set; } = 1f;
    /// <summary>Sea-level fog extinction per metre.</summary>
    public float FogExtinction { get; set; }
    /// <summary>Height over which fog density falls by a factor of e.</summary>
    public float FogScaleHeight { get; set; } = 120f;
    /// <summary>Linear RGB scattering fraction of height fog.</summary>
    public Vector3 FogAlbedo { get; set; } = new(0.95f);
    /// <summary>Henyey-Greenstein asymmetry of fog, from -0.95 to 0.95.</summary>
    public float Anisotropy { get; set; } = 0.55f;
    /// <summary>Cloud coverage from zero to one.</summary>
    public float CloudCoverage { get; set; }
    /// <summary>Cloud bottom above sea level.</summary>
    public float CloudBase { get; set; } = 1200f;
    /// <summary>Vertical depth of the cloud layer.</summary>
    public float CloudThickness { get; set; } = 900f;
    /// <summary>Cloud noise wavelength.</summary>
    public float CloudScale { get; set; } = 800f;
    /// <summary>Cloud extinction per metre at unit density.</summary>
    public float CloudExtinction { get; set; } = 0.012f;
    /// <summary>Minimum intervals within the visible cloud layer, independent of fog sampling (1-64).</summary>
    public int CloudSteps { get; set; } = 8;
    /// <summary>Sunward samples for cloud self-shadowing and cloud shadows on media (0-16).</summary>
    public int CloudLightSteps { get; set; } = 3;
    /// <summary>Diffuse sky illumination of participating media, independent of direct sunlight.</summary>
    public float SkyScatterStrength { get; set; } = 1f;
    /// <summary>Cloud advection velocity in metres per second.</summary>
    public Vector3 Wind { get; set; } = new(8f, 0f, 2f);
    /// <summary>Maximum distance for local media, height fog and clouds.</summary>
    public float MaxDistance { get; set; } = 12000f;
    /// <summary>Quadratically spaced integration intervals per ray, from 1 to 128.</summary>
    public int Steps { get; set; } = 32;
    /// <summary>Maximum temporal retention. Zero disables jitter and reuse.</summary>
    public float HistoryWeight { get; set; } = 0.85f;
    /// <summary>Up to sixteen overlapping fog volumes.</summary>
    public List<AtmosphereVolume> Volumes { get; } = [];

    internal void Validate()
    {
        if (!(SolarLux >= 0 && float.IsFinite(SolarLux) && Aerosol >= 0 && float.IsFinite(Aerosol) &&
            NightNits >= 0 && float.IsFinite(NightNits) && float.IsFinite(SeaLevel) &&
            WaterExtinction >= 0 && float.IsFinite(WaterExtinction) && Finite(WaterRadiance) &&
            WaterRadiance.X >= 0 && WaterRadiance.Y >= 0 && WaterRadiance.Z >= 0 &&
            DayIblIntensity >= 0 && float.IsFinite(DayIblIntensity) &&
            FogExtinction >= 0 && float.IsFinite(FogExtinction) && FogScaleHeight > 0 && float.IsFinite(FogScaleHeight) &&
            AlbedoValid(FogAlbedo) && Anisotropy is >= -0.95f and <= 0.95f &&
            CloudCoverage is >= 0f and <= 1f && float.IsFinite(CloudBase) &&
            CloudThickness > 0 && float.IsFinite(CloudThickness) && CloudScale > 0 && float.IsFinite(CloudScale) &&
            CloudExtinction >= 0 && float.IsFinite(CloudExtinction) && Finite(Wind) &&
            CloudSteps is >= 1 and <= 64 && CloudLightSteps is >= 0 and <= 16 &&
            SkyScatterStrength >= 0 && float.IsFinite(SkyScatterStrength) &&
            MaxDistance > 0 && float.IsFinite(MaxDistance) && Steps is >= 1 and <= 128 &&
            HistoryWeight is >= 0f and <= 1f && Volumes.Count <= MaxVolumes))
        {
            throw new InvalidOperationException("Invalid physical atmosphere settings or volume count.");
        }

        foreach (var v in Volumes)
        {
            if (!(Finite(v.Center) && Finite(v.HalfExtent) && v.HalfExtent.X > 0 && v.HalfExtent.Y > 0 &&
                v.HalfExtent.Z > 0 && v.Extinction >= 0 && float.IsFinite(v.Extinction) && AlbedoValid(v.Albedo) &&
                v.Edge is >= 0f and <= 1f && v.NoiseScale >= 0 && float.IsFinite(v.NoiseScale) &&
                v.NoiseAmount is >= 0f and <= 1f))
            {
                throw new InvalidOperationException("Invalid atmosphere volume bounds or optical properties.");
            }
        }
    }

    private static bool AlbedoValid(Vector3 v) =>
        v.X is >= 0f and <= 1f && v.Y is >= 0f and <= 1f && v.Z is >= 0f and <= 1f;

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
