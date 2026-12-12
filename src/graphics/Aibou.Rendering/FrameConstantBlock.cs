using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering;

[StructLayout(LayoutKind.Sequential)]
internal struct FrameConstantBlock
{
    public Matrix4x4 ViewProj;
    public Matrix4x4 PrevViewProj;
    public Matrix4x4 LightViewProj;
    public Matrix4x4 World;
    public Matrix4x4 PrevWorld;
    public Vector4 CameraPos;
    public Vector4 LightDir;
    public Vector4 LightColor;
    public Vector4 LocalLightCounts; // x=count, y=noMotionVectors
    public LocalLightArray LocalLights;

    /// <summary>Inverse render-target dimensions (xy) and render-target dimensions (zw).</summary>
    public Vector4 ScreenParams;
}
