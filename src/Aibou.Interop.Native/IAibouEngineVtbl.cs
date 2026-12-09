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
public unsafe struct IAibouEngineVtbl
{
    public delegate* unmanaged[Stdcall]<NativeEngineObject*, AibouGuid*, void**, int> QueryInterface;
    public delegate* unmanaged[Stdcall]<NativeEngineObject*, uint> AddRef;
    public delegate* unmanaged[Stdcall]<NativeEngineObject*, uint> Release;
    public delegate* unmanaged[Stdcall]<NativeEngineObject*, AibouCapabilities*, int> GetCapabilities;
    public delegate* unmanaged[Stdcall]<NativeEngineObject*, uint, uint*, int> LoadBuiltinSampleModel;
    public delegate* unmanaged[Stdcall]<NativeEngineObject*, uint, float, float, float, uint*, int> SpawnModelInstance;
    public delegate* unmanaged[Stdcall]<NativeEngineObject*, uint, float, float, float, float, int> UpdateInstancePosition;
    public delegate* unmanaged[Stdcall]<NativeEngineObject*, float, float, float, float, float, float, int> SetCamera;
    public delegate* unmanaged[Stdcall]<NativeEngineObject*, double, int> Tick;
    public delegate* unmanaged[Stdcall]<NativeEngineObject*, AibouFrameStats*, int> GetFrameStats;
}
