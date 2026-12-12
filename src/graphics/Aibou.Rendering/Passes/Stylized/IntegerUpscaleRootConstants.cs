using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root-constant payload for <see cref="IntegerUpscalePass"/> (12 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IntegerUpscaleRootConstants
{
    public uint SourceTextureIndex;
    public uint SourceWidth;
    public uint SourceHeight;
    public uint Scale;
    public uint OffsetX;
    public uint OffsetY;
    public uint Pad0;
    public uint Pad1;
    public float LetterboxR;
    public float LetterboxG;
    public float LetterboxB;
    public float LetterboxA;
}
