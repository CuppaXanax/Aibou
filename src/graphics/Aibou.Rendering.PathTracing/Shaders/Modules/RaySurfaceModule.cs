using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.MToonModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.PbrModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.SurfaceModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

/// <summary>
/// Evaluates the material and lighting of ray hits with the same modules the raster passes use.
/// </summary>
/// <remarks>
/// Shaders that call this module must declare <c>[ShaderDefine("AIBOU_RAY_SURFACE")]</c>, which turns the per-draw constants
/// into per-invocation values that <see cref="LoadRecord"/> fills from the ray scene record of the hit instance.
/// </remarks>
[ShaderModule]
internal static partial class RaySurfaceModule
{
    internal const uint RecordStride = 40u;
    internal const uint AlphaTestFlag = 1u << 0;
    internal const uint BlendFlag = 1u << 1;
    internal const uint CullNoneFlag = 1u << 3;
    internal const uint CullFrontFlag = 1u << 4;
    internal const uint NormalMapFlag = 1u << 6;
    internal const uint FlipBackNormalFlag = 1u << 7;
    internal const int ShadingModelShift = 8;
    internal const int BlendModeShift = 12;

    private const uint MaxSkippedHits = 32u;
    private const uint MaxBlendedLayers = 6u;

    /// <summary>The vertex layout of mesh and posed ray-tracing vertex buffers.</summary>
    internal struct RayVertex
    {
        public float PosX;
        public float PosY;
        public float PosZ;
        public float NormX;
        public float NormY;
        public float NormZ;
        public float Uv0X;
        public float Uv0Y;
        public float TanX;
        public float TanY;
        public float TanZ;
        public float TanW;
        public uint BoneIndex0;
        public uint BoneIndex1;
        public uint BoneIndex2;
        public uint BoneIndex3;
        public float Weight0;
        public float Weight1;
        public float Weight2;
        public float Weight3;
        public float ColorR;
        public float ColorG;
        public float ColorB;
        public float ColorA;
        public float Uv1X;
        public float Uv1Y;
    }

    /// <summary>The surface found by <see cref="TraceSurface"/>.</summary>
    internal struct RaySurfaceHit
    {
        public SurfaceInput Input;
        public SurfaceOutput Surface;
        public uint Flags;
        public uint Visible;
        public uint Instance;
    }

    [ShaderBinding(3, 0, Space = 6)]
    private static GpuBindlessArray<GpuStructuredBuffer<uint>> RayWords;

    [ShaderBinding(3, 1, Space = 5)]
    private static GpuBindlessArray<GpuStructuredBuffer<RayVertex>> RayVertices;

    private static uint Word(uint buffer, uint index) => RayWords[NonUniform(buffer)][index];

    private static Float4 Vector(uint buffer, uint index) => new Float4(
        AsFloat(Word(buffer, index)), AsFloat(Word(buffer, index + 1u)),
        AsFloat(Word(buffer, index + 2u)), AsFloat(Word(buffer, index + 3u)));

    /// <summary>Loads the material constants of one ray scene instance and returns its record flags.</summary>
    internal static uint LoadRecord(uint records, uint instance)
    {
        uint r = instance * RecordStride;
        drawConst.ObjectIndex = Word(records, r + 2u);
        drawConst.DrawFlags = Word(records, r + 4u);
        drawConst.BaseColor = Vector(records, r + 8u);
        drawConst.EmissiveCutoff = Vector(records, r + 12u);
        drawConst.Surface = Vector(records, r + 16u);
        drawConst.Npr = Vector(records, r + 20u);
        drawConst.ShadeColor = Vector(records, r + 24u);
        drawConst.RimColor = Vector(records, r + 28u);
        drawConst.BaseTex = Word(records, r + 32u);
        drawConst.NormalTex = Word(records, r + 33u);
        drawConst.EmissiveTex = Word(records, r + 34u);
        drawConst.MetalRoughTex = Word(records, r + 35u);
        drawConst.RampTex = Word(records, r + 36u);
        drawConst.IlmTex = Word(records, r + 37u);
        drawConst.SdfFaceTex = Word(records, r + 38u);
        drawConst.CustomTex0 = Word(records, r + 39u);
        return Word(records, r + 3u);
    }

    /// <summary>
    /// Clamps an object index to the uploaded records. Object records are bound without a size, and software devices read
    /// them for inactive lanes too, whose index may be anything.
    /// </summary>
    private static uint BoundObjectIndex(uint index) => Min(index, (uint)frameConst.LocalLightCounts.w);

    private static RayVertex LoadVertex(uint buffer, uint index) => RayVertices[NonUniform(buffer)][index];

    private static Float3 DecodeSrgb(Float3 color) => Pow(Max(color, new Float3(0.0f)), new Float3(2.2f));

    /// <summary>
    /// Resolves a hit to the surface a raster draw of the same instance would shade, applying its culling and alpha test.
    /// </summary>
    /// <param name="records">The bindless index of the ray scene records.</param>
    /// <param name="hit">The committed triangle hit.</param>
    /// <param name="direction">The unit ray direction.</param>
    /// <param name="shadowRay">Whether the ray only needs coverage; shadow rays ignore face culling and camera visibility.</param>
    private static RaySurfaceHit ResolveHit(uint records, RayQueryHit hit, Float3 direction, bool shadowRay)
    {
        RaySurfaceHit result = default;
        uint r = hit.InstanceId * RecordStride;
        uint vertices = Word(records, r);
        uint indices = Word(records, r + 1u);
        uint flags = LoadRecord(records, hit.InstanceId);
        result.Flags = flags;
        result.Instance = hit.InstanceId;
        if (shadowRay)
        {
            if ((flags & BlendFlag) != 0u)
            {
                return result;
            }
            if ((flags & AlphaTestFlag) == 0u)
            {
                result.Visible = 1u;
                return result;
            }
        }

        uint first = hit.PrimitiveIndex * 3u;
        RayVertex a = LoadVertex(vertices, Word(indices, first));
        RayVertex b = LoadVertex(vertices, Word(indices, first + 1u));
        RayVertex c = LoadVertex(vertices, Word(indices, first + 2u));
        float wb = hit.Barycentrics.x;
        float wc = hit.Barycentrics.y;
        float wa = 1.0f - wb - wc;
        Float2 uv = new Float2(a.Uv0X, a.Uv0Y) * wa + new Float2(b.Uv0X, b.Uv0Y) * wb + new Float2(c.Uv0X, c.Uv0Y) * wc;
        Float4 baseTexel = AibouSampleBaseColorTexture(uv);
        float alpha = drawConst.BaseColor.w * baseTexel.w;
        if ((flags & AlphaTestFlag) != 0u && drawConst.EmissiveCutoff.w > 0.001f && alpha < drawConst.EmissiveCutoff.w)
        {
            return result;
        }
        if (shadowRay)
        {
            result.Visible = 1u;
            return result;
        }

        drawConst.ObjectIndex = BoundObjectIndex(drawConst.ObjectIndex);
        Float4x4 world = objectData[drawConst.ObjectIndex].World;
        Float3 pa = new Float3(a.PosX, a.PosY, a.PosZ);
        Float3 pb = new Float3(b.PosX, b.PosY, b.PosZ);
        Float3 pc = new Float3(c.PosX, c.PosY, c.PosZ);
        Float3 worldA = Mul(new Float4(pa, 1.0f), world).xyz;
        Float3 worldB = Mul(new Float4(pb, 1.0f), world).xyz;
        Float3 worldC = Mul(new Float4(pc, 1.0f), world).xyz;
        bool front = Dot(direction, Cross(worldB - worldA, worldC - worldA)) < 0.0f;
        if ((flags & CullNoneFlag) == 0u && front == ((flags & CullFrontFlag) != 0u))
        {
            return result;
        }

        SurfaceInput si = default;
        si.WorldPos = worldA * wa + worldB * wb + worldC * wc;
        si.RestPosition = pa * wa + pb * wb + pc * wc;
        si.ObjectPosition = si.RestPosition;
        si.RestNormal = new Float3(a.NormX, a.NormY, a.NormZ) * wa + new Float3(b.NormX, b.NormY, b.NormZ) * wb
            + new Float3(c.NormX, c.NormY, c.NormZ) * wc;
        si.WorldNormal = Normalize(Mul(new Float4(si.RestNormal, 0.0f), world).xyz);
        if ((flags & FlipBackNormalFlag) != 0u && !front)
        {
            si.WorldNormal = -si.WorldNormal;
        }
        Float3 tangent = new Float3(a.TanX, a.TanY, a.TanZ) * wa + new Float3(b.TanX, b.TanY, b.TanZ) * wb
            + new Float3(c.TanX, c.TanY, c.TanZ) * wc;
        Float3 worldTangent = Mul(new Float4(tangent, 0.0f), world).xyz;
        si.WorldTangent = new Float4(worldTangent / Max(Length(worldTangent), 0.000001f), a.TanW);
        si.TexCoord = uv;
        si.AffineTexCoord = uv;
        si.TexCoord1 = new Float2(a.Uv1X, a.Uv1Y) * wa + new Float2(b.Uv1X, b.Uv1Y) * wb + new Float2(c.Uv1X, c.Uv1Y) * wc;
        si.VertexColor = new Float4(a.ColorR, a.ColorG, a.ColorB, a.ColorA) * wa
            + new Float4(b.ColorR, b.ColorG, b.ColorB, b.ColorA) * wb
            + new Float4(c.ColorR, c.ColorG, c.ColorB, c.ColorA) * wc;
        si.ViewDir = -direction;
        si.Material = LoadMaterialGpuParams();
        si.ObjectIndex = drawConst.ObjectIndex;

        SurfaceOutput s = DefaultSurfaceOutput(si);
        // Keep the identity texel exact: WARP can return zero for pow(1, 2.2) inside a ray-query loop.
        Float3 texel = drawConst.BaseTex == InvalidTextureIndex ? new Float3(1.0f) : DecodeSrgb(baseTexel.xyz);
        Float4 metalRough = AibouSampleMetalRoughTexture(uv);
        s.BaseColor = texel * drawConst.BaseColor.xyz;
        s.Alpha = alpha;
        s.Metallic = Saturate(drawConst.Surface.x * metalRough.z);
        s.Roughness = Clamp(drawConst.Surface.y * metalRough.y, 0.04f, 1.0f);
        s.Occlusion = Saturate(drawConst.Surface.w);
        Float3 emissiveTexel = drawConst.EmissiveTex == InvalidTextureIndex
            ? new Float3(1.0f) : DecodeSrgb(AibouSampleEmissiveTexture(uv).xyz);
        s.Emissive = drawConst.EmissiveCutoff.xyz * emissiveTexel;
        s.ShadeColor = drawConst.ShadeColor.xyz * texel;
        s.RimColor = drawConst.RimColor.xyz * metalRough.y;
        if ((flags & NormalMapFlag) != 0u && drawConst.NormalTex != InvalidTextureIndex)
        {
            Float3 sampled = AibouSampleNormalTexture(uv).xyz * 2.0f - new Float3(1.0f);
            Float3 n = si.WorldNormal;
            Float3 projected = si.WorldTangent.xyz - n * Dot(n, si.WorldTangent.xyz);
            if (Dot(projected, projected) > 0.00000001f)
            {
                Float3 t = Normalize(projected);
                Float3 bitangent = Cross(n, t) * (si.WorldTangent.w < 0.0f ? -1.0f : 1.0f);
                float scale = drawConst.Surface.z;
                s.Normal = Normalize(t * (sampled.x * scale) + bitangent * (sampled.y * scale) + n * sampled.z);
            }
        }

        result.Input = si;
        result.Surface = s;
        result.Visible = 1u;
        return result;
    }

    /// <summary>Finds the nearest surface a camera looking along the ray would draw.</summary>
    /// <param name="scene">The scene acceleration structure.</param>
    /// <param name="records">The bindless index of the ray scene records.</param>
    /// <param name="origin">The world-space ray origin.</param>
    /// <param name="direction">The unit ray direction.</param>
    /// <param name="tMin">The minimum hit distance.</param>
    /// <param name="tMax">The maximum hit distance.</param>
    /// <param name="opaqueOnly">Whether blended surfaces are skipped.</param>
    /// <param name="distance">When this method returns, contains the distance to the surface or to the last rejected hit.</param>
    internal static RaySurfaceHit TraceSurface(
        GpuAccelerationStructure scene, uint records, Float3 origin, Float3 direction,
        float tMin, float tMax, bool opaqueOnly, out float distance)
    {
        RaySurfaceHit result = default;
        distance = tMin;
        for (uint i = 0u; i < MaxSkippedHits; i++)
        {
            RayQueryHit hit = TraceClosestHitRay(scene, origin, direction, distance, tMax);
            if (!hit.Hit)
            {
                break;
            }

            distance = hit.Distance;
            RaySurfaceHit candidate = ResolveHit(records, hit, direction, false);
            if (candidate.Visible != 0u && (!opaqueOnly || (candidate.Flags & BlendFlag) == 0u))
            {
                result = candidate;
                break;
            }

            distance = AsFloat(AsUInt(Max(hit.Distance, 0.000001f)) + 1u);
            if (distance >= tMax)
            {
                break;
            }
        }
        return result;
    }

    /// <summary>Tests whether any shadow-casting surface covers the ray after alpha testing.</summary>
    /// <returns>0 when occluded; otherwise, 1.</returns>
    internal static float TraceVisibility(
        GpuAccelerationStructure scene, uint records, Float3 origin, Float3 direction, float tMin, float tMax)
    {
        float visibility = 1.0f;
        float start = tMin;
        for (uint i = 0u; i < MaxSkippedHits; i++)
        {
            RayQueryHit hit = TraceClosestHitRay(scene, origin, direction, start, tMax);
            if (!hit.Hit)
            {
                break;
            }
            if (ResolveHit(records, hit, direction, true).Visible != 0u)
            {
                visibility = 0.0f;
                break;
            }

            start = AsFloat(AsUInt(Max(hit.Distance, 0.000001f)) + 1u);
            if (start >= tMax)
            {
                break;
            }
        }
        return visibility;
    }

    /// <summary>Shades a resolved hit with the lighting model its raster permutation selects.</summary>
    internal static void ShadeRaySurface(RaySurfaceHit hit, float shadow, out Float3 direct, out Float3 indirect)
    {
        uint model = (hit.Flags >> ShadingModelShift) & 15u;
        hit.Input.ObjectIndex = BoundObjectIndex(hit.Input.ObjectIndex);
        Float3 l = Normalize(-frameConst.LightDir.xyz);
        if (model == 2u)
        {
            direct = hit.Surface.BaseColor + hit.Surface.Emissive;
            indirect = new Float3(0.0f);
        }
        else if (model == 1u)
        {
            if (ToonLightingMode() == 1u)
            {
                ShadeMToonUnlitSurface(hit.Surface, hit.Input, hit.Input.ViewDir, out direct, out indirect);
            }
            else
            {
                ShadeMToonSurface(hit.Surface, hit.Input, hit.Input.ViewDir, l, shadow, out direct, out indirect);
            }
        }
        else
        {
            ShadePbrSurface(hit.Surface, hit.Input.WorldPos, hit.Input.WorldTangent.xyz, hit.Input.TexCoord,
                hit.Input.TexCoord1, hit.Input.ObjectIndex, hit.Input.ViewDir, l, shadow, out direct, out indirect);
        }
    }

    /// <summary>Returns the scene fog factor at a distance travelled from the camera.</summary>
    internal static float RayFog(float distance) => frameConst.FogParams.y > frameConst.FogParams.x
        ? Saturate((distance - frameConst.FogParams.x) / Max(frameConst.FogParams.y - frameConst.FogParams.x, 0.001f))
        : 0.0f;

    /// <summary>
    /// Traces and composites the lit surfaces along a secondary ray, front to back.
    /// </summary>
    /// <param name="scene">The scene acceleration structure.</param>
    /// <param name="records">The bindless index of the ray scene records.</param>
    /// <param name="origin">The world-space ray origin.</param>
    /// <param name="direction">The unit ray direction.</param>
    /// <param name="tMin">The minimum hit distance.</param>
    /// <param name="tMax">The maximum hit distance.</param>
    /// <param name="travelled">The path length before this ray, used for fog.</param>
    /// <param name="sunShadows">Whether sunlight at each hit is tested with a shadow ray.</param>
    /// <returns>The composited radiance (rgb) and the fraction of the background that remains visible (a).</returns>
    internal static Float4 TraceRadiance(
        GpuAccelerationStructure scene, uint records, Float3 origin, Float3 direction,
        float tMin, float tMax, float travelled, bool sunShadows)
    {
        Float3 radiance = new Float3(0.0f);
        float transmittance = 1.0f;
        float start = tMin;
        for (uint layer = 0u; layer <= MaxBlendedLayers; layer++)
        {
            // The last iteration only accepts opaque surfaces so a deep blend stack never hides the background geometry.
            RaySurfaceHit hit = TraceSurface(scene, records, origin, direction, start, tMax, layer == MaxBlendedLayers, out float distance);
            if (hit.Visible == 0u)
            {
                break;
            }

            float shadow = 1.0f;
            if (sunShadows && frameConst.LightColor.w > 0.0f)
            {
                Float3 l = Normalize(-frameConst.LightDir.xyz);
                Float3 geometric = hit.Input.WorldNormal * (Dot(hit.Input.WorldNormal, l) < 0.0f ? -1.0f : 1.0f);
                shadow = TraceVisibility(scene, records, hit.Input.WorldPos + geometric * tMin, l, tMin, tMax);
                // The visibility query replaces the material constants of the surface being shaded.
                LoadRecord(records, hit.Instance);
            }

            ShadeRaySurface(hit, shadow, out Float3 direct, out Float3 indirect);
            Float3 color = Lerp(direct + indirect, frameConst.FogColor.xyz, RayFog(travelled + distance));
            if ((hit.Flags & BlendFlag) == 0u)
            {
                radiance += color * transmittance;
                transmittance = 0.0f;
                break;
            }

            uint blend = (hit.Flags >> BlendModeShift) & 7u;
            float alpha = Saturate(hit.Surface.Alpha);
            radiance += color * (blend == 1u ? alpha * transmittance : transmittance);
            transmittance *= blend == 2u ? 1.0f : 1.0f - alpha;
            if (transmittance < 0.01f)
            {
                break;
            }

            start = AsFloat(AsUInt(Max(distance, 0.000001f)) + 1u);
            if (start >= tMax)
            {
                break;
            }
        }
        return new Float4(radiance, transmittance);
    }
}
