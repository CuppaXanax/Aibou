using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Per-frame constant block uploaded to the virtualized geometry Cluster DAG culling, software rasterization, and visibility-buffer resolve shaders.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct VisBufferConstants
{
    /// <summary>The view proj.</summary>
    public Matrix4x4 ViewProj;
    /// <summary>The camera pos.</summary>
    public Vector4 CameraPos;
    /// <summary>The viewport width.</summary>
    public uint ViewportWidth;
    /// <summary>The viewport height.</summary>
    public uint ViewportHeight;
    /// <summary>The cluster count.</summary>
    public uint ClusterCount;
    /// <summary>The indices bindless idx.</summary>
    public uint IndicesBindlessIdx;
    /// <summary>The error threshold pixels.</summary>
    public float ErrorThresholdPixels;
    /// <summary>The visible clusters bindless idx.</summary>
    public uint VisibleClustersBindlessIdx;
    /// <summary>The proj scale y.</summary>
    public float ProjScaleY;
    /// <summary>The vertex normals bindless idx.</summary>
    public uint VertexNormalsBindlessIdx;
    /// <summary>The clusters bindless idx.</summary>
    public uint ClustersBindlessIdx;
    /// <summary>The vertex positions bindless idx.</summary>
    public uint VertexPositionsBindlessIdx;
    /// <summary>The debug mode.</summary>
    public uint DebugMode;
    /// <summary>The frustum scale x.</summary>
    public float FrustumScaleX;
    /// <summary>The frustum scale y.</summary>
    public float FrustumScaleY;
    /// <summary>The hw raster threshold px.</summary>
    public float HwRasterThresholdPx;
    /// <summary>The page flags bindless idx.</summary>
    public uint PageFlagsBindlessIdx;
    /// <summary>The use page streaming.</summary>
    public uint UsePageStreaming;
    internal uint IsOrthographic;
    internal uint VertexColorsBindlessIdx;
    internal uint Pad1;
    internal uint Pad2;
}
