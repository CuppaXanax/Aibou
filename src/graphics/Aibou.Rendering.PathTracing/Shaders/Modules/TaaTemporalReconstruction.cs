using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

[ShaderModule("Aibou/TaaTemporalReconstruction")]
internal static partial class TaaTemporalReconstruction
{
    /// <summary>Maps a stable display UV to the current jittered raster (projection Y is up).</summary>
    public static Float2 RasterUv(Float2 displayUv, Float2 jitter) =>
        displayUv + new Float2(-jitter.x, jitter.y);

    /// <summary>Removes projection jitter from the forward pass's half-NDC motion, converting to UV.</summary>
    public static Float2 DisplayMotion(Float2 motion, Float2 jitterDelta) =>
        new Float2(motion.x + jitterDelta.x, -motion.y - jitterDelta.y);

    /// <summary>Compact interpolating filter with a small negative lobe, zero at 1 and 1.5 texels.</summary>
    public static float ReconstructionWeight(float distance)
    {
        float d2 = distance * distance;
        float window = Saturate(1.0f - d2 / 2.25f);
        return (1.0f - d2) * window * window;
    }

    /// <summary>Sharpen display color only, without overshooting the current neighborhood.</summary>
    public static Float3 Sharpen(Float3 resolved, Float3 mean, Float3 minimum, Float3 maximum, float strength)
    {
        return Clamp(resolved + (resolved - mean) * Saturate(strength),
            Min(minimum, resolved), Max(maximum, resolved));
    }

    /// <summary>Estimates temporal reactivity from color change and moving neighborhood edges.</summary>
    public static float ReactiveResponse(
        Float3 current,
        Float3 history,
        float neighborhoodContrast,
        float motionPixels,
        float reactiveScale,
        float animatedEdgeScale)
    {
        if (!IsFinite(current.x) || !IsFinite(current.y) || !IsFinite(current.z)
            || !IsFinite(history.x) || !IsFinite(history.y) || !IsFinite(history.z)
            || !IsFinite(neighborhoodContrast) || !IsFinite(motionPixels)
            || !IsFinite(reactiveScale) || !IsFinite(animatedEdgeScale))
        {
            return 1.0f;
        }

        float currentLuma = Max(Dot(current, new Float3(0.2126f, 0.7152f, 0.0722f)), 0.0f);
        float historyLuma = Max(Dot(history, new Float3(0.2126f, 0.7152f, 0.0722f)), 0.0f);
        float relativeChange = Abs(currentLuma - historyLuma) / Max(Max(currentLuma, historyLuma), 0.1f);
        Float3 delta = Abs(current - history);
        Float3 peak = Max(current, history);
        float relativeRgb = Max(delta.x, Max(delta.y, delta.z)) / Max(Max(peak.x, Max(peak.y, peak.z)), 0.1f);
        float colorResponse = Saturate(Max(relativeChange, relativeRgb) * Max(reactiveScale, 0.0f));
        float movingEdgeResponse = Saturate(
            Max(neighborhoodContrast, 0.0f) * Max(motionPixels, 0.0f) * Max(animatedEdgeScale, 0.0f));
        return 1.0f - (1.0f - colorResponse) * (1.0f - movingEdgeResponse);
    }

    /// <summary>Returns temporal confidence after comparing current and reprojected depth.</summary>
    public static float DepthConfidence(float currentDepth, float reprojectedDepth, float relativeThreshold)
    {
        if (!IsFinite(currentDepth) || !IsFinite(reprojectedDepth) || !IsFinite(relativeThreshold))
        {
            return 0.0f;
        }

        bool currentSky = currentDepth <= 0.0001f;
        bool reprojectedSky = reprojectedDepth <= 0.0001f;
        if (currentSky || reprojectedSky)
        {
            return currentSky == reprojectedSky ? 1.0f : 0.0f;
        }

        float threshold = Max(relativeThreshold, 1e-4f);
        float relativeDifference = Abs(currentDepth - reprojectedDepth) / Max(Max(currentDepth, reprojectedDepth), 1e-4f);
        return 1.0f - Saturate((relativeDifference - threshold) / threshold);
    }

    /// <summary>Combines response and depth confidence into a bounded history weight.</summary>
    public static float ComputeHistoryWeight(float requestedWeight, float reactivity, float depthConfidence)
    {
        if (!IsFinite(requestedWeight) || !IsFinite(reactivity) || !IsFinite(depthConfidence))
        {
            return 0.0f;
        }

        return Clamp(requestedWeight, 0.0f, 0.97f)
            * (1.0f - Saturate(reactivity))
            * Saturate(depthConfidence);
    }

    private static bool IsFinite(float value) =>
        value < 3.402823e+38f && value > -3.402823e+38f;
}
