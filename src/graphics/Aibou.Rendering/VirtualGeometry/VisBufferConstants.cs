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
    public float ErrorThreshold;
    public uint VisibleClustersBindlessIdx;
    public uint Pad1;
    public uint Pad2;
}
