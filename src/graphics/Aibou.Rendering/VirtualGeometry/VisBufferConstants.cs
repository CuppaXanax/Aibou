using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Per-frame constant block uploaded to the virtualized geometry Cluster DAG culling, software rasterization, and visibility-buffer resolve shaders.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct VisBufferConstants
{
    public Matrix4x4 ViewProj;
    public Vector4 CameraPos;
    public uint ViewportWidth;
    public uint ViewportHeight;
    public uint ClusterCount;
    public uint IndicesBindlessIdx;
    public float ErrorThresholdPixels;
    public uint VisibleClustersBindlessIdx;
    public float ProjScaleY;
    public uint VertexNormalsBindlessIdx;
    public uint ClustersBindlessIdx;
    public uint VertexPositionsBindlessIdx;
    public uint DebugMode;
    public float FrustumScaleX;
    public float FrustumScaleY;
    public float HwRasterThresholdPx;
    public uint PageFlagsBindlessIdx;
    public uint UsePageStreaming;
}
