using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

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
        Float3 totalIrr = new Float3(0.0f);
        for (int dz = 0; dz < 2; dz++)
        {
            float wz = dz == 0 ? 1.0f - f.z : f.z;
            int pk = Min(baseIdx.z + dz, dimZ - 1);
            for (int dy = 0; dy < 2; dy++)
            {
                float wy = dy == 0 ? 1.0f - f.y : f.y;
                int pj = Min(baseIdx.y + dy, dimY - 1);
                int ty = pk * dimY + pj;
                for (int dx = 0; dx < 2; dx++)
                {
                    float wx = dx == 0 ? 1.0f - f.x : f.x;
                    float w = wx * wy * wz;
                    int pi = Min(baseIdx.x + dx, dimX - 1);
                    int txBase = pi * 3;
                    Float4 shR = giProbesTex.Load(new Int3(txBase, ty, 0));
                    Float4 shG = giProbesTex.Load(new Int3(txBase + 1, ty, 0));
                    Float4 shB = giProbesTex.Load(new Int3(txBase + 2, ty, 0));

                    Float3 irr = new Float3(
                        Max(0.0f, shR.x * 0.28209479f + (shR.y * n.y + shR.z * n.z + shR.w * n.x) * 0.48860251f),
                        Max(0.0f, shG.x * 0.28209479f + (shG.y * n.y + shG.z * n.z + shG.w * n.x) * 0.48860251f),
                        Max(0.0f, shB.x * 0.28209479f + (shB.y * n.y + shB.z * n.z + shB.w * n.x) * 0.48860251f));
                    totalIrr += irr * w;
                }
            }
        }

        return totalIrr;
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