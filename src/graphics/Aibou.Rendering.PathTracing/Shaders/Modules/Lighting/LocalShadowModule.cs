using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>
/// Declares local-light shadow atlas sampling using linearized depth and tile-clamped PCF.
/// </summary>
[ShaderModule("Aibou/Lighting/LocalShadow")]
internal static partial class LocalShadowModule
{
    private static float LinearizeLocalShadowDepth(float ndcZ, float nearZ, float farZ) =>
        (nearZ * farZ) / Max(farZ - ndcZ * (farZ - nearZ), 1e-5f);

    private static bool HasLocalShadowResources() =>
        lightingConst.LocalShadowTex.x != InvalidTextureIndex &&
        lightingConst.ClusterBuffers.w != InvalidTextureIndex;

    private static float LoadLocalShadowDepth(Float2 centerPx, Float2 offset, Float2 tileMinPx, Float2 tileMaxPx)
    {
        Float2 samplePx = Clamp(centerPx + offset, tileMinPx, tileMaxPx);
        return localShadowAtlas.Load(new Int3((int)samplePx.x, (int)samplePx.y, 0));
    }

    private static float CompareLocalShadowDepth(
        Float2 centerPx,
        Float2 offset,
        Float2 tileMinPx,
        Float2 tileMaxPx,
        float nearZ,
        float farZ,
        float linearRef,
        float worldBias)
    {
        float depth = LoadLocalShadowDepth(centerPx, offset, tileMinPx, tileMaxPx);
        float linearSample = LinearizeLocalShadowDepth(depth, nearZ, farZ);
        return linearSample + worldBias >= linearRef ? 1.0f : 0.0f;
    }

    internal static float ComputeLocalShadowContactBias(
        float regularBias,
        float baseBias,
        float texelWorld,
        float nDotL,
        float blockerGap,
        float contactRange)
    {
        if (blockerGap < 0.0f || blockerGap > contactRange)
        {
            return regularBias;
        }

        float reducedSlopeBias = baseBias + texelWorld * (0.15f + 0.35f * (1.0f - Saturate(nDotL)));
        return Min(regularBias, reducedSlopeBias);
    }

    internal static float ComputeLocalShadowContactFilterRadius(float softnessCap) =>
        softnessCap > 0.0f ? Min(softnessCap, 0.5f) : 0.0f;

    internal static float CompareLocalShadowContactDepth(
        float linearSample,
        float linearRef,
        float regularBias,
        float baseBias,
        float texelWorld,
        float nDotL,
        float contactRange,
        bool contactRefinement)
    {
        float blockerGap = linearRef - linearSample;
        float bias = contactRefinement
            ? ComputeLocalShadowContactBias(regularBias, baseBias, texelWorld, nDotL, blockerGap, contactRange)
            : regularBias;
        return linearSample + bias >= linearRef ? 1.0f : 0.0f;
    }

    private static float CompareLocalShadowDepthWithContact(
        Float2 centerPx,
        Float2 offset,
        Float2 tileMinPx,
        Float2 tileMaxPx,
        float nearZ,
        float farZ,
        float linearRef,
        float regularBias,
        float baseBias,
        float texelWorld,
        float nDotL,
        float contactRange)
    {
        float depth = LoadLocalShadowDepth(centerPx, offset, tileMinPx, tileMaxPx);
        float linearSample = LinearizeLocalShadowDepth(depth, nearZ, farZ);
        return CompareLocalShadowContactDepth(
            linearSample,
            linearRef,
            regularBias,
            baseBias,
            texelWorld,
            nDotL,
            contactRange,
            true);
    }

    private static float SampleLegacyLocalShadowPcf(
        Float2 centerPx,
        Float2 tileMinPx,
        Float2 tileMaxPx,
        float nearZ,
        float farZ,
        float linearRef,
        float worldBias)
    {
        float vis = 0.0f;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                vis += CompareLocalShadowDepth(
                    centerPx,
                    new Float2((float)dx, (float)dy),
                    tileMinPx,
                    tileMaxPx,
                    nearZ,
                    farZ,
                    linearRef,
                    worldBias);
            }
        }

        return vis * (1.0f / 9.0f);
    }

    private static float SampleSoftLocalShadowPcf(
        Float2 centerPx,
        Float2 tileMinPx,
        Float2 tileMaxPx,
        float nearZ,
        float farZ,
        float linearRef,
        float worldBias,
        float baseBias,
        float texelWorld,
        float nDotL,
        float softnessCap,
        bool refineContact)
    {
        // The fixed 3x3 search and filter bound work; each tap is clamped to this face's atlas tile.
        float searchRadius = Min(softnessCap, 4.0f);
        float blockerDepthSum = 0.0f;
        float blockerCount = 0.0f;
        for (int searchY = -1; searchY <= 1; searchY++)
        {
            for (int searchX = -1; searchX <= 1; searchX++)
            {
                Float2 offset = new Float2((float)searchX, (float)searchY) * searchRadius;
                float depth = LoadLocalShadowDepth(centerPx, offset, tileMinPx, tileMaxPx);
                float linearSample = LinearizeLocalShadowDepth(depth, nearZ, farZ);
                if (linearSample + worldBias < linearRef)
                {
                    blockerDepthSum += linearSample;
                    blockerCount += 1.0f;
                }
            }
        }

        if (blockerCount == 0.0f)
        {
            return 1.0f;
        }

        float blockerDepth = blockerDepthSum / blockerCount;
        float blockerGap = Max(linearRef - blockerDepth, 0.0f);
        float contactRange = Max(nearZ, linearRef * 0.025f);
        bool refineNearContact = refineContact && blockerGap <= contactRange;
        float filterRadius = refineNearContact
            ? ComputeLocalShadowContactFilterRadius(softnessCap)
            : Clamp(softnessCap * blockerGap / Max(blockerDepth, nearZ), Min(1.0f, softnessCap), softnessCap);

        float visibility = 0.0f;
        for (int filterY = -1; filterY <= 1; filterY++)
        {
            for (int filterX = -1; filterX <= 1; filterX++)
            {
                Float2 offset = new Float2((float)filterX, (float)filterY) * filterRadius;
                if (refineNearContact)
                {
                    visibility += CompareLocalShadowDepthWithContact(
                        centerPx,
                        offset,
                        tileMinPx,
                        tileMaxPx,
                        nearZ,
                        farZ,
                        linearRef,
                        worldBias,
                        baseBias,
                        texelWorld,
                        nDotL,
                        contactRange);
                }
                else
                {
                    visibility += CompareLocalShadowDepth(
                        centerPx,
                        offset,
                        tileMinPx,
                        tileMaxPx,
                        nearZ,
                        farZ,
                        linearRef,
                        worldBias);
                }
            }
        }

        return visibility * (1.0f / 9.0f);
    }

    private static float SampleLocalShadowTile(Float3 worldPos, Float3 n, Float3 l, int shadowSlot, bool cubeFace)
    {
        LocalShadowData sd = localShadowData[(uint)shadowSlot];
        Float4 clip = Mul(new Float4(worldPos, 1.0f), sd.ViewProj);
        if (clip.w <= 1e-6f)
        {
            return 1.0f;
        }

        Float3 ndc = clip.xyz / clip.w;
        Float2 tileUv = new Float2(ndc.x * 0.5f + 0.5f, 0.5f - ndc.y * 0.5f);
        // A dominant-axis tie projects exactly onto a cube edge. Keep the face and clamp its taps.
        if (!cubeFace && (tileUv.x <= 0.0f || tileUv.x >= 1.0f || tileUv.y <= 0.0f || tileUv.y >= 1.0f))
        {
            return 1.0f;
        }

        if (ndc.z <= 0.0f || ndc.z >= 1.0f)
        {
            return 1.0f;
        }

        float atlasSize = lightingConst.LocalShadowParams.x;
        Float2 tileMinPx = sd.AtlasRect.xy * atlasSize + new Float2(1.0f, 1.0f);
        Float2 tileMaxPx = (sd.AtlasRect.xy + sd.AtlasRect.zw) * atlasSize - new Float2(2.0f, 2.0f);
        Float2 atlasUv = sd.AtlasRect.xy + tileUv * sd.AtlasRect.zw;
        Float2 centerPx = atlasUv * atlasSize;

        float nearZ = sd.DepthParams.x;
        float farZ = sd.DepthParams.y;
        float linearRef = LinearizeLocalShadowDepth(ndc.z, nearZ, farZ);
        float texelWorld = linearRef * sd.DepthParams.z;
        float nDotL = Saturate(Dot(n, l));
        float worldBias = sd.DepthParams.w + texelWorld * (0.75f + 1.5f * (1.0f - nDotL));

        float softnessCap = lightingConst.LocalShadowParams.z;
        if (!(softnessCap > 0.0f))
        {
            if (lightingConst.LocalShadowTex.w != 0u)
            {
                float centerDepth = LoadLocalShadowDepth(
                    centerPx,
                    new Float2(0.0f, 0.0f),
                    tileMinPx,
                    tileMaxPx);
                float centerLinear = LinearizeLocalShadowDepth(centerDepth, nearZ, farZ);
                float centerGap = linearRef - centerLinear;
                float contactRange = Max(nearZ, linearRef * 0.025f);
                if (centerGap >= 0.0f && centerGap <= contactRange)
                {
                    float contactRadius = ComputeLocalShadowContactFilterRadius(softnessCap);
                    float contactVisibility = 0.0f;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            contactVisibility += CompareLocalShadowDepthWithContact(
                                centerPx,
                                new Float2((float)dx, (float)dy) * contactRadius,
                                tileMinPx,
                                tileMaxPx,
                                nearZ,
                                farZ,
                                linearRef,
                                worldBias,
                                sd.DepthParams.w,
                                texelWorld,
                                nDotL,
                                contactRange);
                        }
                    }

                    return contactVisibility * (1.0f / 9.0f);
                }
            }

            return SampleLegacyLocalShadowPcf(centerPx, tileMinPx, tileMaxPx, nearZ, farZ, linearRef, worldBias);
        }

        softnessCap = Min(softnessCap, 16.0f);
        return SampleSoftLocalShadowPcf(
            centerPx,
            tileMinPx,
            tileMaxPx,
            nearZ,
            farZ,
            linearRef,
            worldBias,
            sd.DepthParams.w,
            texelWorld,
            nDotL,
            softnessCap,
            lightingConst.LocalShadowTex.w != 0u);
    }

    /// <summary>
    /// Evaluates shadowed visibility for a spot light assigned to a slot in the budgeted local shadow atlas.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded fragment.</param>
    /// <param name="n">The unit world-space surface normal.</param>
    /// <param name="l">The unit vector from the shaded point toward the light.</param>
    /// <param name="shadowSlot">The atlas slot index, or a negative value when unshadowed.</param>
    /// <returns>The light visibility in <c>[0, 1]</c>.</returns>
    internal static float SampleLocalSpotShadow(Float3 worldPos, Float3 n, Float3 l, int shadowSlot)
    {
        if (shadowSlot < 0 || (float)shadowSlot >= lightingConst.LocalShadowParams.w || !HasLocalShadowResources())
        {
            return 1.0f;
        }

        return SampleLocalShadowTile(worldPos, n, l, shadowSlot, false);
    }

    /// <summary>Chooses a point-light cube face for a direction from the shaded point toward the light.</summary>
    internal static int SelectLocalPointShadowFace(Float3 l)
    {
        Float3 fromLight = -l;
        if (Dot(fromLight, fromLight) <= 1e-6f)
        {
            return -1;
        }

        Float3 absDirection = Abs(fromLight);
        if (absDirection.x >= absDirection.y && absDirection.x >= absDirection.z)
        {
            return fromLight.x >= 0.0f ? 0 : 1;
        }

        if (absDirection.y >= absDirection.z)
        {
            return fromLight.y >= 0.0f ? 2 : 3;
        }

        return fromLight.z >= 0.0f ? 4 : 5;
    }

    /// <summary>
    /// Samples a point light's cube shadow using six consecutive slots ordered +X, -X, +Y, -Y, +Z, -Z.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded fragment.</param>
    /// <param name="n">The unit world-space surface normal.</param>
    /// <param name="l">The unit vector from the shaded point toward the light.</param>
    /// <param name="baseSlot">The first of the six consecutive shadow slots.</param>
    /// <returns>The light visibility in <c>[0, 1]</c>.</returns>
    internal static float SampleLocalPointShadow(Float3 worldPos, Float3 n, Float3 l, int baseSlot)
    {
        if (baseSlot < 0 || !HasLocalShadowResources() ||
            (float)(baseSlot + 5) >= lightingConst.LocalShadowParams.w)
        {
            return 1.0f;
        }

        int face = SelectLocalPointShadowFace(l);
        if (face < 0)
        {
            return 1.0f;
        }

        return SampleLocalShadowTile(worldPos, n, l, baseSlot + face, true);
    }
}
