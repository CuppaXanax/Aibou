using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.LightProfileMappingModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>Samples baked spot cookies and point/spot IES distributions from the shared profile buffer.</summary>
[ShaderModule("Aibou/Lighting/LightProfile")]
internal static partial class LightProfileModule
{
    private const float ProfileWidth = 64.0f;
    private const float ProfileHeight = 64.0f;

    /// <summary>Evaluates cookie and IES multipliers for a local light; <paramref name="l"/> points from receiver to light.</summary>
    internal static float SampleLightProfile(LocalLightData light, Float3 l)
    {
        float result = 1.0f;
        if (IsSpot(light) && light.Controls.y > 0.0f)
        {
            result *= SampleCookie(light, l, (uint)(light.Controls.y + 0.5f));
        }

        if (!IsArea(light) && light.Controls.z > 0.0f)
        {
            result *= SampleIes(light, l, (uint)(light.Controls.z + 0.5f));
        }

        return result;
    }

    private static bool IsSpot(LocalLightData light)
    {
        float type = light.DirectionAndType.w;
        return type == 1.0f || type == 3.0f || type == 5.0f;
    }

    private static bool IsArea(LocalLightData light)
    {
        float type = light.DirectionAndType.w;
        return type == 6.0f || type == 7.0f;
    }

    private static float SampleCookie(LocalLightData light, Float3 l, uint slot)
    {
        Float3 uv = CookieCoordinates(light.DirectionAndType.xyz, light.SpotAngles.y, l);
        return uv.z > 0.0f ? SampleClamped(slot, uv.x, uv.y) : 0.0f;
    }

    private static float SampleIes(LocalLightData light, Float3 l, uint slot)
    {
        Float2 uv = IesCoordinates(IsSpot(light), light.DirectionAndType.xyz, l);
        return SampleWrapped(slot, uv.x, uv.y);
    }

    private static float SampleClamped(uint slot, float u, float v)
    {
        float x = Clamp(u * ProfileWidth - 0.5f, 0.0f, ProfileWidth - 1.0f);
        float y = Clamp(v * ProfileHeight - 0.5f, 0.0f, ProfileHeight - 1.0f);
        int xFloor = (int)Floor(x);
        int yFloor = (int)Floor(y);
        uint x0 = (uint)Clamp((float)xFloor, 0.0f, ProfileWidth - 1.0f);
        uint y0 = (uint)Clamp((float)yFloor, 0.0f, ProfileHeight - 1.0f);
        uint x1 = Min(x0 + 1u, (uint)ProfileWidth - 1u);
        uint y1 = Min(y0 + 1u, (uint)ProfileHeight - 1u);
        float tx = Clamp(x - Floor(x), 0.0f, 1.0f);
        float ty = Clamp(y - Floor(y), 0.0f, 1.0f);
        return Bilinear(slot, x0, x1, y0, y1, tx, ty);
    }

    private static float SampleWrapped(uint slot, float u, float v)
    {
        float x = Frac(u) * ProfileWidth - 0.5f;
        float y = Clamp(v * ProfileHeight - 0.5f, 0.0f, ProfileHeight - 1.0f);
        int xFloor = (int)Floor(x);
        int yFloor = (int)Floor(y);
        int wrappedX0 = xFloor < 0 ? xFloor + (int)ProfileWidth : xFloor;
        int wrappedX1 = wrappedX0 + 1 >= (int)ProfileWidth ? 0 : wrappedX0 + 1;
        uint x0 = (uint)wrappedX0;
        uint x1 = (uint)wrappedX1;
        uint y0 = (uint)Clamp((float)yFloor, 0.0f, ProfileHeight - 1.0f);
        uint y1 = Min(y0 + 1u, (uint)ProfileHeight - 1u);
        float tx = x - Floor(x);
        float ty = Clamp(y - Floor(y), 0.0f, 1.0f);
        return Bilinear(slot, x0, x1, y0, y1, tx, ty);
    }

    private static float Bilinear(uint slot, uint x0, uint x1, uint y0, uint y1, float tx, float ty)
    {
        float top = Lerp(Load(slot, x0, y0), Load(slot, x1, y0), tx);
        float bottom = Lerp(Load(slot, x0, y1), Load(slot, x1, y1), tx);
        return Lerp(top, bottom, ty);
    }

    private static float Load(uint slot, uint x, uint y)
    {
        uint profileStart = slot - 1u;
        uint sampleIndex = profileStart + y * (uint)ProfileWidth + x;
        return lightProfileData[sampleIndex];
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
