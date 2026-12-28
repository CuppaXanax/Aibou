namespace Aibou.Rendering.Outdoors.PCG;

/// <summary>Normalized terrain material weights shared by terrain shading and PCG filters.</summary>
public readonly record struct TerrainBiomeWeights(float Grass, float Forest, float Rock, float Sand, float Wetland)
{
    /// <summary>Returns the semantic layer bits whose weights are nonzero.</summary>
    public PCGLayerMask Layers
    {
        get
        {
            PCGLayerMask mask = PCGLayerMask.None;
            if (Grass > 0f)
            {
                mask |= PCGLayerMask.Grass;
            }

            if (Forest > 0f)
            {
                mask |= PCGLayerMask.Tree | PCGLayerMask.Shrub;
            }

            if (Rock > 0f)
            {
                mask |= PCGLayerMask.Rock;
            }

            if (Sand > 0f)
            {
                mask |= PCGLayerMask.Sand;
            }

            if (Wetland > 0f)
            {
                mask |= PCGLayerMask.Wetland;
            }

            return mask;
        }
    }

    /// <summary>Evaluates normalized default weights from slope, altitude, moisture, and riverbank influence.</summary>
    public static TerrainBiomeWeights Evaluate(float slope, float altitude, float moisture, float riverbank = 0f)
    {
        static float Smooth(float a, float b, float value)
        {
            float t = Math.Clamp((value - a) / (b - a), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        float rock = Smooth(0.18f, 0.68f, slope);
        float alpine = Smooth(1800f, 2800f, altitude);
        float sand = (1f - Smooth(2f, 18f, altitude)) * (1f - Smooth(0.2f, 0.55f, moisture));
        float wet = Math.Clamp(Math.Max(riverbank, moisture * (1f - rock)), 0f, 1f);
        float forest = (1f - rock) * Smooth(0.2f, 0.55f, moisture) * (1f - alpine);
        float grass = Math.Max(0f, 1f - rock - sand - wet - forest);
        float sum = grass + forest + rock + sand + wet;
        return sum > 1e-6f
            ? new(grass / sum, forest / sum, rock / sum, sand / sum, wet / sum)
            : new(1f, 0f, 0f, 0f, 0f);
    }
}
