using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules;

[ShaderModule("Aibou/TaaTemporalReconstruction")]
internal static partial class TaaTemporalReconstruction
{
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
        float colorResponse = Saturate(relativeChange * Max(reactiveScale, 0.0f));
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
