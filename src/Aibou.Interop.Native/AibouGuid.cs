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
public struct AibouGuid : IEquatable<AibouGuid>
{
    public uint Data1;
    public ushort Data2;
    public ushort Data3;
    public ulong Data4;

    public bool Equals(AibouGuid other) =>
        Data1 == other.Data1 && Data2 == other.Data2 && Data3 == other.Data3 && Data4 == other.Data4;
}
