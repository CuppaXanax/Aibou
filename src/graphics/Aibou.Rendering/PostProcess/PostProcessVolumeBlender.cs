using System.Numerics;

namespace Aibou.Rendering.PostProcess;

/// <summary>Blends active post-process volumes without per-evaluation allocations.</summary>
public static class PostProcessVolumeBlender
{
    /// <summary>Evaluates the base profile and all containing or nearby volumes into <paramref name="output"/>.</summary>
    public static void Evaluate(Vector3 cameraPos, ReadOnlySpan<PostProcessVolume> volumes,
        PostProcessProfile baseProfile, PostProcessProfile output)
    {
        ArgumentNullException.ThrowIfNull(baseProfile);
        ArgumentNullException.ThrowIfNull(output);
        if (!ReferenceEquals(output, baseProfile))
        {
            output.ClearMaterials();
            output.Exposure = baseProfile.Exposure;
            output.Tonemap = baseProfile.Tonemap;
            output.TonemapSettings = baseProfile.TonemapSettings;
            output.BloomIntensity = baseProfile.BloomIntensity;
            output.BloomThreshold = baseProfile.BloomThreshold;
            output.VignetteIntensity = baseProfile.VignetteIntensity;
            output.VignetteSmoothness = baseProfile.VignetteSmoothness;
            output.FilmGrainIntensity = baseProfile.FilmGrainIntensity;
            output.ChromaticAberration = baseProfile.ChromaticAberration;
            output.LensDistortion = baseProfile.LensDistortion;
            output.LensFlareIntensity = baseProfile.LensFlareIntensity;
            output.LensDirtIntensity = baseProfile.LensDirtIntensity;
            output.TaaHistoryWeight = baseProfile.TaaHistoryWeight;
            output.TaaSharpening = baseProfile.TaaSharpening;
            output.DofFocusDistance = baseProfile.DofFocusDistance;
            output.DofFocalRange = baseProfile.DofFocalRange;
            output.DofMaxBlurRadius = baseProfile.DofMaxBlurRadius;
            output.BokehIntensity = baseProfile.BokehIntensity;
            output.BokehThreshold = baseProfile.BokehThreshold;
            output.BokehBladeCount = baseProfile.BokehBladeCount;
            output.BokehAnamorphicRatio = baseProfile.BokehAnamorphicRatio;
            output.BokehRotationRadians = baseProfile.BokehRotationRadians;
            for (int i = 0; i < baseProfile.Materials.Count; i++)
            {
                output.AddMaterial(baseProfile.Materials[i].Material, baseProfile.Materials[i].Stage,
                    baseProfile.Materials[i].Enabled, baseProfile.Materials[i].Weight);
            }
        }

        bool hasPrevious = false;
        int previousPriority = 0;
        while (true)
        {
            bool found = false;
            int nextPriority = int.MaxValue;
            for (int i = 0; i < volumes.Length; i++)
            {
                ref readonly PostProcessVolume volume = ref volumes[i];
                if (!volume.Enabled || volume.Profile is null || (hasPrevious && volume.Priority <= previousPriority))
                {
                    continue;
                }

                if (!found || volume.Priority < nextPriority)
                {
                    found = true;
                    nextPriority = volume.Priority;
                }
            }
            if (!found)
            {
                break;
            }

            for (int i = 0; i < volumes.Length; i++)
            {
                ref readonly PostProcessVolume volume = ref volumes[i];
                if (volume.Priority != nextPriority || !volume.Enabled || volume.Profile is null)
                {
                    continue;
                }

                float weight = volume.GetWeight(cameraPos);
                if (weight > 0f)
                {
                    output.BlendInto(output, volume.Profile, weight);
                }
            }
            previousPriority = nextPriority;
            hasPrevious = true;
        }
    }
}
