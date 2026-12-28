using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>CPU-callable directions to cookie and IES texture coordinates, shared by raster and path lighting.</summary>
[ShaderModule("Aibou/Lighting/LightProfileMapping")]
internal static partial class LightProfileMappingModule
{
    private const float Pi = 3.14159265f;
    private const float TwoPi = 6.28318531f;

    /// <summary>Maps a direction from the receiver to a spot light to cookie coordinates (xy); z is zero outside the cookie.</summary>
    internal static Float3 CookieCoordinates(Float3 spotDirection, float outerCosine, Float3 l)
    {
        Float3 forward = Normalize(spotDirection);
        Float3 outgoing = -l;
        float axisCosine = Dot(outgoing, forward);
        if (axisCosine <= outerCosine)
        {
            return new Float3(0.0f);
        }

        float sine = Sqrt(Max(1.0f - outerCosine * outerCosine, 0.0f));
        float tangent = sine / Max(Abs(outerCosine), 1e-5f);
        float denominator = Max(axisCosine * tangent, 1e-5f);
        Float3 right = SpotRight(forward);
        Float3 up = Normalize(Cross(forward, right));
        float u = Dot(outgoing, right) / denominator * 0.5f + 0.5f;
        float v = 0.5f - Dot(outgoing, up) / denominator * 0.5f;
        float inside = u < 0.0f || u > 1.0f || v < 0.0f || v > 1.0f ? 0.0f : 1.0f;
        return new Float3(u, v, inside);
    }

    /// <summary>Maps a unit direction from the receiver to a light to IES azimuth and polar coordinates.</summary>
    internal static Float2 IesCoordinates(bool isSpot, Float3 spotDirection, Float3 l)
    {
        Float3 outgoing = -l;
        if (isSpot)
        {
            Float3 forward = Normalize(spotDirection);
            Float3 right = SpotRight(forward);
            Float3 up = Normalize(Cross(forward, right));
            outgoing = new Float3(Dot(outgoing, right), -Dot(outgoing, forward), Dot(outgoing, up));
        }

        outgoing = outgoing / Sqrt(Max(Dot(outgoing, outgoing), 1e-8f));
        return new Float2(
            Frac(Atan2(outgoing.x, outgoing.z) / TwoPi),
            Acos(Clamp(-outgoing.y, -1.0f, 1.0f)) / Pi);
    }

    private static Float3 SpotRight(Float3 forward)
    {
        Float3 referenceUp = Abs(forward.y) > 0.99f
            ? new Float3(0.0f, 0.0f, 1.0f)
            : new Float3(0.0f, 1.0f, 0.0f);
        return Normalize(Cross(referenceUp, forward));
    }
}