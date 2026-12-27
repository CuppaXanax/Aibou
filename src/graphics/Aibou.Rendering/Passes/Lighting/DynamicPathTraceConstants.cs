using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

[StructLayout(LayoutKind.Sequential)]
internal struct DynamicPathTraceConstants
{
    public uint Width;
    public uint Height;
    public uint TlasIndex;
    public uint ResultIndex;
    public uint DataIndex;
    public uint TriangleCount;
    public uint EmitterCount;
    public uint MaxBounces;
    public Vector4 Environment;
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
