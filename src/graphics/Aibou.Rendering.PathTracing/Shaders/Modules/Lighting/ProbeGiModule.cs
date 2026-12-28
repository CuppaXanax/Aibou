using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>
/// Declares trilinear sampling of the SH-L1 irradiance probe grid, published as the <c>Hlsl/Aibou/Lighting/ProbeGi.hlsli</c>
/// and <c>Wgsl/Aibou/Lighting/ProbeGi.wgsli</c> include files.
/// </summary>
[ShaderModule("Aibou/Lighting/ProbeGi")]
internal static partial class ProbeGiModule
{
    /// <summary>
    /// Trilinearly interpolates the irradiance of the eight probes surrounding a point.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded point.</param>
    /// <param name="n">The unit world-space normal.</param>
    /// <returns>The probe irradiance, or black when probe GI is disabled.</returns>
    internal static Float3 SampleProbeGi(Float3 worldPos, Float3 n)
    {
        if ((lightingConst.TexIndices.w & 4u) == 0u || lightingConst.TexIndices.z == InvalidTextureIndex)
        {
            return new Float3(0.0f);
        }

        int dimX = (int)lightingConst.GiGridDims.x;
        int dimY = (int)lightingConst.GiGridDims.y;
        int dimZ = (int)lightingConst.GiGridDims.z;
        if (dimX < 2 || dimY < 2 || dimZ < 2)
        {
            return new Float3(0.0f);
        }

        Float3 biased = worldPos + n * (lightingConst.GiGridOrigin.w * 0.25f);
        Float3 g = (biased - lightingConst.GiGridOrigin.xyz) * lightingConst.GiGridDims.w;
        Float3 clamped = Clamp(g, new Float3(0.0f), new Float3((float)dimX - 1.0001f, (float)dimY - 1.0001f, (float)dimZ - 1.0001f));
        Float3 baseCell = Floor(clamped);
        Int3 baseIdx = new Int3((int)baseCell.x, (int)baseCell.y, (int)baseCell.z);
        Float3 f = clamped - baseCell;
        Float4 basis = new Float4(0.28209479f, n.y * 0.48860251f, n.z * 0.48860251f, n.x * 0.48860251f);
        int x0 = baseIdx.x * 3;
        int x1 = Min(baseIdx.x + 1, dimX - 1) * 3;
        int y0 = baseIdx.y;
        int y1 = Min(y0 + 1, dimY - 1);
        int z0 = baseIdx.z * dimY;
        int z1 = Min(baseIdx.z + 1, dimZ - 1) * dimY;
        Float3 low = Lerp(ProbeRow(x0, x1, y0 + z0, basis, f.x), ProbeRow(x0, x1, y1 + z0, basis, f.x), f.y);
        Float3 high = Lerp(ProbeRow(x0, x1, y0 + z1, basis, f.x), ProbeRow(x0, x1, y1 + z1, basis, f.x), f.y);
        return Lerp(low, high, f.z);
    }

    private static Float3 ProbeRow(int x0, int x1, int row, Float4 basis, float fraction)
    {
        return Lerp(ProbeIrradiance(x0, row, basis), ProbeIrradiance(x1, row, basis), fraction);
    }

    private static Float3 ProbeIrradiance(int x, int row, Float4 basis)
    {
        Float4 red = giProbesTex.Load(new Int3(x, row, 0));
        Float4 green = giProbesTex.Load(new Int3(x + 1, row, 0));
        Float4 blue = giProbesTex.Load(new Int3(x + 2, row, 0));
        return Max(new Float3(0.0f), new Float3(Dot(red, basis), Dot(green, basis), Dot(blue, basis)));
    }

    /// <summary>
    /// Bilinearly samples the runtime-uploaded 2D baked UV2 irradiance lightmap when active
    /// (<c>(lightingConst.TexIndices.w &amp; 16u) != 0u</c>). Returns RGB irradiance and coverage mask in A.
    /// </summary>
    /// <param name="uv2">The normalized secondary UV coordinates.</param>
    /// <returns>Irradiance in XYZ and validity weight in W (0 when inactive or unmapped).</returns>
    internal static Float4 SampleBakedLightmap(Float2 uv2)
    {
        if ((lightingConst.TexIndices.w & 16u) == 0u || lightingConst.SceneDepthTex.w == InvalidTextureIndex)
        {
            return new Float4(0.0f);
        }

        uint packedDims = lightingConst.LocalShadowTex.z;
        int width = (int)(packedDims & 0xFFFFu);
        int height = (int)(packedDims >> 16);
        if (width < 1 || height < 1)
        {
            return new Float4(0.0f);
        }

        float u = Saturate(uv2.x) * (float)(width - 1);
        float v = Saturate(uv2.y) * (float)(height - 1);
        int x0 = (int)Floor(u);
        int y0 = (int)Floor(v);
        int x1 = Min(x0 + 1, width - 1);
        int y1 = Min(y0 + 1, height - 1);
        float fx = u - (float)x0;
        float fy = v - (float)y0;

        Float4 c00 = bakedLightmapTex.Load(new Int3(x0, y0, 0));
        Float4 c10 = bakedLightmapTex.Load(new Int3(x1, y0, 0));
        Float4 c01 = bakedLightmapTex.Load(new Int3(x0, y1, 0));
        Float4 c11 = bakedLightmapTex.Load(new Int3(x1, y1, 0));
        return Lerp(Lerp(c00, c10, fx), Lerp(c01, c11, fx), fy);
    }
}