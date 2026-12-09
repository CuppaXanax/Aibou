using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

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
}
