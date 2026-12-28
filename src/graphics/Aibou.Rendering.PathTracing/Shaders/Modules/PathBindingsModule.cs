using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.HybridSampling;
using static Aibou.Rendering.PathTracing.Shaders.Modules.ReflectionWeights;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.GpuRadianceCacheModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.LightProfileMappingModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathBsdf;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathLightModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathRandom;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathSurfaceModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

[ShaderModule(RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class PathBindingsModule
{
    internal struct ConstantsData
    {
        public uint Width;
        public uint Height;
        public uint TlasIndex;
        public uint ResultIndex;
        public uint DataIndex;
        public uint TriangleCount;
        public uint EmitterCount;
        public uint MaxBounces;
        public Float4 Environment;
        public uint CameraDriven;
        public uint HistoryColorOutputUavIndex;
        public uint HistoryGeometryOutputUavIndex;
        public uint HistoryCount;
        public uint PointCount;
        public uint HistoryColorIndex;
        public uint FrameNumber;
        public uint IsOrthographic;
        public uint NormalDepthIndex;
        public uint SpotCount;
        public uint HistoryGeometryIndex;
        public uint CameraDataIndex;
        public uint AlternateSampling;
        public uint BvhDataIndex;
        public uint BvhNodeCount;
        public uint RadianceCacheReadIndex;
        public uint RadianceCacheStagingIndex;
        public uint EmitterOffset;
        public uint PreviousPositionOffset;
        public uint MotionIndex;
        public uint WorldRadianceCacheReadIndex;
        public uint WorldRadianceCacheStagingIndex;
        public uint Padding0;
        public uint Padding1;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    internal static ConstantsData Constants;

    [IfDefined("AIBOU_RAY_QUERY")]
    [ShaderBinding(1, 0, Space = 9, BindlessIndexField = "Constants.TlasIndex")]
    internal static GpuAccelerationStructure SceneTlas;

    [IfDefined("AIBOU_COMPUTE_TRAVERSAL")]
    [ShaderBinding(1, 9, Space = 4, BindlessIndexField = "Constants.BvhDataIndex")]
    internal static GpuStructuredBuffer<Float4> BvhNodes;

    [ShaderBinding(1, 1, Space = 2, BindlessIndexField = "Constants.ResultIndex")]
    internal static GpuRwTexture2D<Float4> Result;

    [ShaderBinding(1, 2, Space = 4, BindlessIndexField = "Constants.DataIndex")]
    internal static GpuStructuredBuffer<Float4> Data;

    [ShaderBinding(1, 8, Space = 4, BindlessIndexField = "Constants.CameraDataIndex")]
    internal static GpuStructuredBuffer<Float4> CameraData;

    [ShaderBinding(1, 3, Space = 1, BindlessIndexField = "Constants.HistoryColorIndex")]
    internal static GpuTexture2D<Float4> HistoryColor;

    [ShaderBinding(1, 4, Space = 1, BindlessIndexField = "Constants.HistoryGeometryIndex")]
    internal static GpuTexture2D<Float4> HistoryGeometry;

    [ShaderBinding(1, 5, Space = 1, BindlessIndexField = "Constants.NormalDepthIndex")]
    internal static GpuTexture2D<Float4> NormalDepth;

    [ShaderBinding(1, 6, Space = 2, BindlessIndexField = "Constants.HistoryColorOutputUavIndex")]
    internal static GpuRwTexture2D<Float4> HistoryColorOutput;

    [ShaderBinding(1, 7, Space = 2, BindlessIndexField = "Constants.HistoryGeometryOutputUavIndex")]
    internal static GpuRwTexture2D<Float4> HistoryGeometryOutput;

    [ShaderBinding(0, 1, Register = 0)]
    internal static GpuRwStructuredBuffer<uint> RadianceCacheClaims;

    [IfDefined("AIBOU_PATH_AOVS")]
    [ShaderBinding(0, 2, Register = 1)]
    internal static GpuRwStructuredBuffer<Float4> PathAovOutput;

    [ShaderBinding(3, 0, Space = 1)]
    internal static GpuBindlessArray<GpuTexture2D<Float4>> MaterialTextures;

    [ShaderBinding(2, 0, Register = 0)]
    internal static GpuSampler LinearWrap;

    [ShaderBinding(1, 10, Space = 1, BindlessIndexField = "Constants.RadianceCacheReadIndex")]
    internal static GpuTexture2D<Float4> RadianceCachePrev;

    [ShaderBinding(1, 11, Space = 2, BindlessIndexField = "Constants.RadianceCacheStagingIndex")]
    internal static GpuRwTexture2D<Float4> RadianceCacheStaging;

    [ShaderBinding(1, 12, Space = 1, BindlessIndexField = "Constants.MotionIndex")]
    internal static GpuTexture2D<Float4> Motion;

    [ShaderBinding(1, 13, Space = 1, BindlessIndexField = "Constants.WorldRadianceCacheReadIndex")]
    internal static GpuTexture2D<Float4> WorldRadianceCachePrev;

    [ShaderBinding(1, 14, Space = 2, BindlessIndexField = "Constants.WorldRadianceCacheStagingIndex")]
    internal static GpuRwTexture2D<Float4> WorldRadianceCacheStaging;
}
