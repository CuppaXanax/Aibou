using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.ReflectionWeights;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

[AibouShader("AibouReflectionResolve", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class HybridReflectionResolveShader
{
    internal struct ConstantsData
    {
        public uint Width, Height, TraceIndex, DepthIndex;
        public uint MotionIndex, PreviousIndex, GeometryIndex, CurrentIndex;
        public uint SurfaceIndex, HdrIndex;
        public float Intensity, HistoryWeight;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ConstantsData Constants;

    [ShaderBinding(1, 0, Space = 1, BindlessIndexField = "Constants.TraceIndex")]
    private static GpuTexture2D<Float4> Trace;
    [ShaderBinding(1, 1, Space = 1, BindlessIndexField = "Constants.DepthIndex")]
    private static GpuTexture2D<Float4> NormalDepth;
    [ShaderBinding(1, 2, Space = 1, BindlessIndexField = "Constants.MotionIndex")]
    private static GpuTexture2D<Float4> Motion;
    [ShaderBinding(1, 3, Space = 1, BindlessIndexField = "Constants.PreviousIndex")]
    private static GpuTexture2D<Float4> Previous;
    [ShaderBinding(1, 4, Space = 1, BindlessIndexField = "Constants.GeometryIndex")]
    private static GpuTexture2D<Float4> Geometry;
    [ShaderBinding(1, 5, Space = 2, BindlessIndexField = "Constants.CurrentIndex")]
    private static GpuRwTexture2D<Float4> Current;
    [ShaderBinding(1, 6, Space = 2, BindlessIndexField = "Constants.SurfaceIndex")]
    private static GpuRwTexture2D<Float4> Surface;
    [ShaderBinding(1, 7, Space = 2, BindlessIndexField = "Constants.HdrIndex")]
    private static GpuRwTexture2D<Float4> Hdr;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    internal static void ReflectionResolveCS([SvDispatchThreadId] UInt3 id)
    {
        if (id.x >= Constants.Width || id.y >= Constants.Height)
        {
            return;
        }
        UInt2 pixel = new UInt2(id.x, id.y);
        Int3 coord = new Int3((int)id.x, (int)id.y, 0);
        Float4 center = NormalDepth.Load(coord);
        Float4 sampleColor = Trace.Load(coord);
        Surface.Store(pixel, center);
        if (sampleColor.w <= 0.0f)
        {
            Current.Store(pixel, new Float4(0.0f));
            return;
        }

        float roughness = DecodeRoughness(center.xyz);
        Float3 sum = sampleColor.xyz;
        float total = 1.0f;
        Float3 low = sum;
        Float3 high = sum;
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                int sx = (int)id.x + x;
                int sy = (int)id.y + y;
                if ((x == 0 && y == 0) || sx < 0 || sy < 0 || sx >= (int)Constants.Width || sy >= (int)Constants.Height)
                {
                    continue;
                }
                Int3 neighbor = new Int3(sx, sy, 0);
                float agreement = SurfaceAgreement(center, NormalDepth.Load(neighbor));
                if (agreement > 0.0f)
                {
                    Float3 color = Trace.Load(neighbor).xyz;
                    low = Min(low, color);
                    high = Max(high, color);
                    float weight = agreement * roughness / (float)(x * x + y * y);
                    sum += color * weight;
                    total += weight;
                }
            }
        }
        Float3 filtered = sum / total;
        Float2 mv = Motion.Load(coord).xy;
        Float2 size = new Float2((float)Constants.Width, (float)Constants.Height);
        Float2 prior = new Float2((float)id.x, (float)id.y) + new Float2(0.5f) - new Float2(mv.x, -mv.y) * size;
        if (Constants.HistoryWeight > 0.0f && prior.x >= 0.0f && prior.y >= 0.0f && prior.x < size.x && prior.y < size.y)
        {
            Int3 address = new Int3((int)prior.x, (int)prior.y, 0);
            float agreement = SurfaceAgreement(center, Geometry.Load(address));
            Float3 history = Previous.Load(address).xyz;
            float reactivity = Saturate(Length(history - filtered) / (0.1f + Length(filtered)));
            float weight = Constants.HistoryWeight * agreement * (1.0f - reactivity) * Saturate(1.0f - Length(mv) * 8.0f);
            filtered = Lerp(filtered, Clamp(history, low, high), weight);
        }
        Current.Store(pixel, new Float4(filtered, sampleColor.w));
        Float4 hdr = Hdr.Load(pixel);
        float blend = Constants.Intensity * sampleColor.w * (1.0f - roughness * roughness);
        Hdr.Store(pixel, new Float4(Lerp(hdr.xyz, filtered, blend), hdr.w));
    }
}
