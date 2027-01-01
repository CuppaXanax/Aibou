namespace Aibou.Shaders;

/// <summary>Lighting at the evaluated surface, in world space and linear light.</summary>
public struct LightValues
{
    /// <summary>Unit vector toward the camera.</summary>
    public Float3 ViewDirection;
    /// <summary>Unit vector toward the directional light.</summary>
    public Float3 LightDirection;
    /// <summary>Directional radiance including intensity, before shadowing.</summary>
    public Float3 LightColor;
    /// <summary>Directional visibility, zero in full shadow.</summary>
    public float Shadow;
    /// <summary>Diffuse irradiance including receiver lightmaps or sky and probe GI.</summary>
    public Float3 AmbientIrradiance;
    /// <summary>Summed local-light radiance using the evaluated material response.</summary>
    public Float3 LocalLights;
}
