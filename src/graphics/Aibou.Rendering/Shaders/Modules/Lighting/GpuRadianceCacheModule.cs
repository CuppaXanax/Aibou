using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// GPU-resident 3-cascade adaptive spatial-hash radiance cache with normal-aware leak rejection,
/// 4-slot linear probing, exponential moving accumulation, and age-based eviction.
/// </summary>
[ShaderModule("Aibou/Lighting/GpuRadianceCache")]
internal static partial class GpuRadianceCacheModule
{
    internal const uint CacheEntryMask = 16383u; // 16,384 entries
    internal const uint ProbeBucketLength = 4u;
    internal const float MaxEntryAgeFrames = 64.0f;

    internal static uint SelectCascade(Float3 worldPos, Float3 cameraPos)
    {
        Float3 delta = worldPos - cameraPos;
        float distSq = Dot(delta, delta);
        if (distSq < 64.0f) // < 8m
        {
            return 0u;
        }

        if (distSq < 400.0f) // < 20m
        {
            return 1u;
        }

        return 2u;
    }

    internal static float CascadeCellSize(uint cascade)
    {
        if (cascade == 0u)
        {
            return 0.5f;
        }

        if (cascade == 1u)
        {
            return 1.0f;
        }

        return 2.0f;
    }

    internal static uint HashCacheCell(Float3 worldPos, Float3 normal, uint cascade)
    {
        float invCell = 1.0f / CascadeCellSize(cascade);
        int cx = (int)Floor(worldPos.x * invCell);
        int cy = (int)Floor(worldPos.y * invCell);
        int cz = (int)Floor(worldPos.z * invCell);
        uint nOctant = (normal.x >= 0.0f ? 1u : 0u)
            | (normal.y >= 0.0f ? 2u : 0u)
            | (normal.z >= 0.0f ? 4u : 0u);

        uint h = (uint)cx * 73856093u;
        h ^= (uint)cy * 19349663u;
        h ^= (uint)cz * 83492791u;
        h ^= (cascade * 2654435761u) ^ (nOctant * 2246822519u);
        h ^= h >> 16;
        h *= 0x7feb352du;
        h ^= h >> 15;
        return h & CacheEntryMask;
    }

    internal static UInt2 CacheSlot0Coord(uint entry) =>
        new UInt2((entry & 127u) * 2u, entry >> 7);

    internal static UInt2 CacheSlot1Coord(uint entry) =>
        new UInt2((entry & 127u) * 2u + 1u, entry >> 7);

    internal static bool IsCacheEntryCompatible(Float4 slot0, Float4 slot1, Float3 normal, float nowFrame)
    {
        if (slot0.w < 1.0f)
        {
            return false;
        }

        if (Abs(nowFrame - slot1.w) > MaxEntryAgeFrames)
        {
            return false;
        }

        return Dot(slot1.xyz, normal) >= 0.5f;
    }

    internal static Float4 AccumulateCacheRadiance(Float4 existingSlot0, Float3 sampleRadiance)
    {
        float count = Min(existingSlot0.w + 1.0f, 32.0f);
        float alpha = Max(0.08f, 1.0f / count);
        Float3 blended = Lerp(existingSlot0.xyz, sampleRadiance, alpha);
        return new Float4(blended, count);
    }
}
