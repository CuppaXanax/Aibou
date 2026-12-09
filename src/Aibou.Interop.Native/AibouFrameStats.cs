using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;

namespace Aibou.Interop.Native;

[StructLayout(LayoutKind.Sequential)]
public struct AibouFrameStats
{
    public ulong FrameIndex;
    public double LastCpuFrameMs;
    public double LastGpuFrameMs;
    public int DrawCalls;
    public int RenderGraphPasses;
    public int ActiveInstances;
}
