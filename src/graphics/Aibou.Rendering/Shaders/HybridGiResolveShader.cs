using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.ReflectionWeights;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

[AibouShader("AibouHybridGiResolve", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class HybridGiResolveShader
{
    internal struct ConstantsData
    {
        public uint Width, Height, RasterWidth, RasterHeight;
        public uint ColorIndex, GeometryIndex, NormalDepthIndex, HdrIndex;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    internal static ConstantsData Constants;
    [ShaderBinding(1, 0, Space = 1, BindlessIndexField = "Constants.ColorIndex")]
    internal static GpuTexture2D<Float4> Color;
    [ShaderBinding(1, 1, Space = 1, BindlessIndexField = "Constants.GeometryIndex")]
    internal static GpuTexture2D<Float4> Geometry;
    [ShaderBinding(1, 2, Space = 1, BindlessIndexField = "Constants.NormalDepthIndex")]
    internal static GpuTexture2D<Float4> NormalDepth;
    [ShaderBinding(1, 3, Space = 2, BindlessIndexField = "Constants.HdrIndex")]
    internal static GpuRwTexture2D<Float4> Hdr;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    internal static void HybridGiResolveCS([SvDispatchThreadId] UInt3 id)
    {
        if (id.x >= Constants.RasterWidth || id.y >= Constants.RasterHeight)
        {
            return;
        }
        Float4 center = NormalDepth.Load(new Int3((int)id.x, (int)id.y, 0));
        if (center.w <= 0.0005f || Dot(center.xyz, center.xyz) < 0.1f)
        {
            return;
        }
        Float2 uv = new Float2(((float)id.x + 0.5f) / (float)Constants.RasterWidth, ((float)id.y + 0.5f) / (float)Constants.RasterHeight);
        Float2 grid = uv * new Float2((float)Constants.Width, (float)Constants.Height) - new Float2(0.5f);
        Float2 first = Floor(grid);
        Float2 frac = grid - first;
        Float3 sum = new Float3(0.0f);
        float total = 0.0f;
        // At 1:1 the bilinear footprint collapses to one texel. Blend the
        // four axial neighbors with the center, rejecting other surfaces.
        bool fullSize = Constants.Width == Constants.RasterWidth && Constants.Height == Constants.RasterHeight;
        if (fullSize)
        {
            sum = Color.Load(new Int3((int)id.x, (int)id.y, 0)).xyz;
            total = 1.0f;
        }
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                int sx = fullSize ? (int)id.x + x + y - 1 : (int)first.x + x;
                int sy = fullSize ? (int)id.y + x - y : (int)first.y + y;
                Int3 coord = new Int3(Clamp(sx, 0, (int)Constants.Width - 1),
                    Clamp(sy, 0, (int)Constants.Height - 1), 0);
                float spatial = fullSize ? 0.5f
                    : (x == 0 ? 1.0f - frac.x : frac.x) * (y == 0 ? 1.0f - frac.y : frac.y);
                float w = SurfaceAgreement(center, Geometry.Load(coord)) * spatial;
                total += w;
                sum += w * Color.Load(coord).xyz;
            }
        }
        if (total > 0.01f)
        {
            UInt2 pixel = new UInt2(id.x, id.y);
            Float4 hdr = Hdr.Load(pixel);
            // Forward lighting already contains ambient and specular. Add only bounced scene radiance,
            // using the raster response as a bounded diffuse tint rather than replacing direct shading.
            Float3 tint = Saturate(hdr.xyz / (hdr.xyz + new Float3(0.35f)));
            Hdr.Store(pixel, new Float4(hdr.xyz + tint * (sum / total), hdr.w));
        }
    }
}
