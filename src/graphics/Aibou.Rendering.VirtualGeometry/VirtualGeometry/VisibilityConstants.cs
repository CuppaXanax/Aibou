using Aibou.Shaders;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Constant buffer shared by the virtualized geometry cull, rasterization, and resolve shaders.
/// </summary>
internal struct VisibilityConstants
{
    public Float4x4 ViewProj;
    public Float4 CameraPos;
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
    public uint IsOrthographic;
    public uint VertexColorsBindlessIdx;
    public uint Pad1;
    public uint Pad2;
}
