using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

[ShaderModule("Aibou/AtmosphereHistory")]
internal static partial class AtmosphereHistory
{
    /// <summary>Projects a world position through the previous view-projection matrix.</summary>
    /// <param name="worldPosition">World-space position to reproject.</param>
    /// <param name="row0">CPU matrix column used to produce clip-space x.</param>
    /// <param name="row1">CPU matrix column used to produce clip-space y.</param>
    /// <param name="row3">CPU matrix column used to produce clip-space w.</param>
    /// <returns>Previous-frame UV, or (-1, -1) when the point cannot be projected.</returns>
    public static Float2 PreviousUv(Float3 worldPosition, Float4 row0, Float4 row1, Float4 row3)
    {
        if (!IsFinite(worldPosition.x) || !IsFinite(worldPosition.y) || !IsFinite(worldPosition.z)
            || !IsFinite(row0.x) || !IsFinite(row0.y) || !IsFinite(row0.z) || !IsFinite(row0.w)
            || !IsFinite(row1.x) || !IsFinite(row1.y) || !IsFinite(row1.z) || !IsFinite(row1.w)
            || !IsFinite(row3.x) || !IsFinite(row3.y) || !IsFinite(row3.z) || !IsFinite(row3.w))
        {
            return new Float2(-1.0f);
        }

        float clipX = worldPosition.x * row0.x + worldPosition.y * row0.y + worldPosition.z * row0.z + row0.w;
        float clipY = worldPosition.x * row1.x + worldPosition.y * row1.y + worldPosition.z * row1.z + row1.w;
        float clipW = worldPosition.x * row3.x + worldPosition.y * row3.y + worldPosition.z * row3.z + row3.w;
        if (!IsFinite(clipX) || !IsFinite(clipY) || !IsFinite(clipW) || clipW <= 1e-6f)
        {
            return new Float2(-1.0f);
        }

        float ndcX = clipX / clipW;
        float ndcY = clipY / clipW;
        if (!IsFinite(ndcX) || !IsFinite(ndcY))
        {
            return new Float2(-1.0f);
        }

        return new Float2(ndcX * 0.5f + 0.5f, 0.5f - ndcY * 0.5f);
    }

    /// <summary>Resolves current in-scattering against depth-validated temporal history.</summary>
    /// <param name="current">Current-frame RGB in-scattering and camera-forward depth (zero for sky).</param>
    /// <param name="previous">Reprojected history RGB in-scattering and its stored depth (zero for sky).</param>
    /// <param name="expectedDepth">Expected previous-frame camera-forward depth (zero for sky).</param>
    /// <param name="historyWeight">Maximum history contribution.</param>
    /// <param name="reactivity">Amount of current-frame response to favor over history.</param>
    /// <returns>Resolved RGB in-scattering and current camera-forward depth (zero for sky).</returns>
    public static Float4 Resolve(Float4 current, Float4 previous, float expectedDepth, float historyWeight, float reactivity)
    {
        if (!IsFinite(current.x) || !IsFinite(current.y) || !IsFinite(current.z)
            || !IsFinite(current.w) || current.w < 0.0f)
        {
            return new Float4(0.0f);
        }

        Float4 currentResult = new(
            Max(current.x, 0.0f),
            Max(current.y, 0.0f),
            Max(current.z, 0.0f),
            current.w);

        if (!IsFinite(previous.x) || !IsFinite(previous.y) || !IsFinite(previous.z)
            || !IsFinite(previous.w) || previous.w < 0.0f
            || !IsFinite(expectedDepth) || expectedDepth < 0.0f
            || !IsFinite(historyWeight) || !IsFinite(reactivity))
        {
            return currentResult;
        }

        bool currentSky = current.w <= 0.0f;
        bool expectedSky = expectedDepth <= 0.0f;
        bool previousSky = previous.w <= 0.0f;
        if (currentSky != expectedSky || expectedSky != previousSky)
        {
            return currentResult;
        }

        if (!currentSky)
        {
            float depthTolerance = Max(0.02f, expectedDepth * 0.02f);
            if (Abs(previous.w - expectedDepth) > depthTolerance)
            {
                return currentResult;
            }
        }

        float currentLuminance = Max(Dot(currentResult.xyz, new Float3(0.2126f, 0.7152f, 0.0722f)), 0.0f);
        Float3 previousRgb = Max(previous.xyz, new Float3(0.0f));
        float previousLuminance = Max(Dot(previousRgb, new Float3(0.2126f, 0.7152f, 0.0722f)), 0.0f);

        float clipRange = currentLuminance * 0.5f + 0.01f;
        float clippedLuminance = Clamp(previousLuminance, Max(currentLuminance - clipRange, 0.0f), currentLuminance + clipRange);
        if (previousLuminance > 1e-6f)
        {
            previousRgb *= clippedLuminance / previousLuminance;
        }
        else
        {
            previousRgb = new Float3(0.0f);
        }

        float relativeChange = Abs(currentLuminance - previousLuminance) / Max(Max(currentLuminance, previousLuminance), 0.01f);
        float lightResponse = Saturate(1.0f - relativeChange * 1.5f);
        float weight = Saturate(historyWeight) * (1.0f - Saturate(reactivity)) * lightResponse;
        Float3 resolved = currentResult.xyz * (1.0f - weight) + previousRgb * weight;
        return new Float4(resolved, current.w);
    }

    private static bool IsFinite(float value) =>
        value < 3.402823e+38f && value > -3.402823e+38f;
}
