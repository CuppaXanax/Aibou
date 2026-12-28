using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>
/// GPU-resident 3-cascade adaptive spatial-hash radiance cache math with exact key-tag collision validation,
/// octahedral normal encoding, leak rejection, exponential moving accumulation, and age-based eviction.
/// </summary>
[ShaderModule("Aibou/Lighting/GpuRadianceCache")]
internal static partial class GpuRadianceCacheModule
{
    internal const uint CacheEntryMask = 16383u; // 16,384 entries
    internal const uint InvalidCacheDescriptorIndex = 0xFFFFFFFFu;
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

    /// <summary>
    /// Computes an independent non-zero 32-bit verification tag for the quantized cell, cascade, and normal octant
    /// to reject hash-table collisions without mixing unrelated cells' radiance.
    /// </summary>
    internal static uint ComputeCacheKeyTag(Float3 worldPos, Float3 normal, uint cascade)
    {
        float invCell = 1.0f / CascadeCellSize(cascade);
        int cx = (int)Floor(worldPos.x * invCell);
        int cy = (int)Floor(worldPos.y * invCell);
        int cz = (int)Floor(worldPos.z * invCell);
        uint nOctant = (normal.x >= 0.0f ? 1u : 0u)
            | (normal.y >= 0.0f ? 2u : 0u)
            | (normal.z >= 0.0f ? 4u : 0u);

        uint tag = (uint)cx * 2246822519u;
        tag ^= (uint)cy * 3266489917u;
        tag ^= (uint)cz * 668265263u;
        tag ^= (cascade * 374761393u) + (nOctant * 1597334677u);
        tag ^= tag >> 13;
        tag *= 0x85ebca6bu;
        tag ^= tag >> 16;
        return tag | 1u;
    }

    internal static Float2 EncodeOctNormal(Float3 n)
    {
        float l1 = Abs(n.x) + Abs(n.y) + Abs(n.z);
        Float2 oct = l1 > 1e-6f ? new Float2(n.x / l1, n.y / l1) : new Float2(0.0f, 0.0f);
        if (n.z < 0.0f)
        {
            float ox = (1.0f - Abs(oct.y)) * (oct.x >= 0.0f ? 1.0f : -1.0f);
            float oy = (1.0f - Abs(oct.x)) * (oct.y >= 0.0f ? 1.0f : -1.0f);
            oct = new Float2(ox, oy);
        }

        return oct;
    }

    internal static Float3 DecodeOctNormal(Float2 oct)
    {
        Float3 n = new Float3(oct.x, oct.y, 1.0f - Abs(oct.x) - Abs(oct.y));
        if (n.z < 0.0f)
        {
            float nx = (1.0f - Abs(n.y)) * (n.x >= 0.0f ? 1.0f : -1.0f);
            float ny = (1.0f - Abs(n.x)) * (n.y >= 0.0f ? 1.0f : -1.0f);
            n = new Float3(nx, ny, n.z);
        }

        return Normalize(n);
    }

    internal static Float4 PackCacheMeta(Float3 normal, uint keyTag, float frameNumber)
    {
        Float2 oct = EncodeOctNormal(normal);
        return new Float4(oct.x, oct.y, AsFloat(keyTag), frameNumber);
    }

    internal static UInt2 CacheSlot0Coord(uint entry) =>
        new UInt2((entry & 127u) * 2u, entry >> 7);

    internal static UInt2 CacheSlot1Coord(uint entry) =>
        new UInt2((entry & 127u) * 2u + 1u, entry >> 7);

    internal static bool IsCacheEntryCompatible(Float4 slot0, Float4 slot1, uint expectedKeyTag, Float3 normal, float nowFrame)
    {
        if (slot0.w < 1.0f)
        {
            return false;
        }

        if (AsUInt(slot1.z) != expectedKeyTag)
        {
            return false;
        }

        if (!IsCacheFresh(nowFrame, slot1.w))
        {
            return false;
        }

        return Dot(DecodeOctNormal(slot1.xy), normal) >= 0.5f;
    }

    // The timestamp stores only the low 16 bits of the frame number.
    internal static bool IsCacheFresh(float nowFrame, float writtenFrame)
    {
        float age = nowFrame - writtenFrame;
        return (age < 0.0f ? age + 65536.0f : age) <= MaxEntryAgeFrames;
    }

    internal static bool IsCacheMetaMatch(Float4 prevSlot0, Float4 prevSlot1, Float4 propSlot1, float nowFrame)
    {
        if (prevSlot0.w < 1.0f)
        {
            return false;
        }

        if (AsUInt(prevSlot1.z) != AsUInt(propSlot1.z))
        {
            return false;
        }

        if (!IsCacheFresh(nowFrame, prevSlot1.w))
        {
            return false;
        }

        return Dot(DecodeOctNormal(prevSlot1.xy), DecodeOctNormal(propSlot1.xy)) >= 0.5f;
    }

    internal static Float4 AccumulateCacheRadiance(Float4 existingSlot0, Float3 sampleRadiance)
    {
        float count = Min(existingSlot0.w + 1.0f, 32.0f);
        float alpha = Max(0.08f, 1.0f / count);
        Float3 blended = Lerp(existingSlot0.xyz, sampleRadiance, alpha);
        return new Float4(blended, count);
    }
}
