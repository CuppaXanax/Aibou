using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering;

[StructLayout(LayoutKind.Sequential)]
internal struct FrameConstantBlock
{
    public Matrix4x4 ViewProj;
    public Matrix4x4 PrevViewProj;
    public Matrix4x4 LightViewProj;
    public Vector4 CameraPos;
    public Vector4 LightDir;
    public Vector4 LightColor;
    public Vector4 LocalLightCounts; // x=count, y=noMotionVectors, z=timeSeconds

    /// <summary>Inverse render-target dimensions (xy) and render-target dimensions (zw).</summary>
    public Vector4 ScreenParams;

    /// <summary>Virtual viewport dimensions for vertex grid snapping, or zero to disable.</summary>
    public Vector4 VertexSnapResolution;

    /// <summary>Active viewport rectangle in render-target pixels (x, y, width, height).</summary>
    public Vector4 ViewportRect;

    /// <summary>Per-vertex depth cue start and end distances in XY.</summary>
    public Vector4 FogParams;

    /// <summary>The depth-cue target color in RGB.</summary>
    public Vector4 FogColor;
}
