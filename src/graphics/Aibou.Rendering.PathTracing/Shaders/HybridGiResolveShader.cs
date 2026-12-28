using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.ReflectionWeights;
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
        Float3 localMin = new Float3(65504.0f);
        Float3 localMax = new Float3(0.0f);
        Float3 centerColor = new Float3(0.0f);
        float centerColorWeight = 0.0f;
        // At 1:1 the bilinear footprint collapses to one texel. Blend the
        // four axial neighbors with the center, rejecting other surfaces.
        bool fullSize = Constants.Width == Constants.RasterWidth && Constants.Height == Constants.RasterHeight;
        if (fullSize)
        {
            Float4 centerSample = Color.Load(new Int3((int)id.x, (int)id.y, 0));
            sum = centerSample.xyz;
            total = 1.0f;
            centerColor = centerSample.xyz;
            centerColorWeight = centerSample.w;
            localMin = centerSample.xyz;
            localMax = centerSample.xyz;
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
                Float4 sampleGeometry = Geometry.Load(coord);
                float agreement = SurfaceAgreement(center, sampleGeometry);
                float planeDistance = Abs(sampleGeometry.w - center.w) *
                    Max(Abs(Normalize(center.xyz).z), 0.1f);
                float planeWeight = Exp(-planeDistance / Max(0.01f, center.w * 0.01f));
                Float4 sampleColor = Color.Load(coord);
                float varianceWeight = 1.0f;
                if (centerColorWeight > 0.0f)
                {
                    float centerLuminance = Luminance(centerColor);
                    float sampleLuminance = Luminance(sampleColor.xyz);
                    float varianceScale = Max(0.03f, centerLuminance * 0.25f);
                    varianceWeight = Exp(-Abs(sampleLuminance - centerLuminance) / varianceScale);
                }
                float w = agreement * planeWeight * varianceWeight * spatial;
                total += w;
                sum += w * sampleColor.xyz;
                if (w > 0.001f)
                {
                    localMin = Min(localMin, sampleColor.xyz);
                    localMax = Max(localMax, sampleColor.xyz);
                }
            }
        }
        if (total > 0.01f)
        {
            Float3 reconstructed = Clamp(sum / total, localMin, localMax);
            UInt2 pixel = new UInt2(id.x, id.y);
            Float4 hdr = Hdr.Load(pixel);
            // Forward lighting already contains ambient and specular. Add only bounced scene radiance,
            // using the raster response as a bounded diffuse tint rather than replacing direct shading.
            Float3 tint = Saturate(hdr.xyz / (hdr.xyz + new Float3(0.35f)));
            Hdr.Store(pixel, new Float4(hdr.xyz + tint * reconstructed, hdr.w));
        }
    }

    private static float Luminance(Float3 color) =>
        color.x * 0.2126f + color.y * 0.7152f + color.z * 0.0722f;
}
