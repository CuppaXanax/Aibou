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
internal struct DrawRootConstants
{
    public Vector4 BaseColor;
    public Vector4 ShadeColor;
    public Vector4 MaterialParams; // x=ShadingModel, y=Metallic, z=Roughness, w=MToonShift
    public Vector4 MToonParams;    // x=Toony, y=RimPower, z=MorphWeight0, w=BoneCount
    public Vector4 RimColor;       // xyz=RimColor, w=AlphaCutoff
    public uint BaseColorTexIdx;
    public uint Pad0;
    public uint Pad1;
    public uint Pad2;
}
