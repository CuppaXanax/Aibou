using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>Four-DWORD LDR FXAA constant payload.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FxaaRootConstants
{
    /// <summary>Bindless LDR texture index.</summary>
    public uint LdrTextureIndex;
    /// <summary>Whether FXAA filtering is active.</summary>
    public uint Enabled;
    /// <summary>Padding for uniform alignment.</summary>
    public uint Padding0;
    /// <summary>Padding for uniform alignment.</summary>
    public uint Padding1;
}
