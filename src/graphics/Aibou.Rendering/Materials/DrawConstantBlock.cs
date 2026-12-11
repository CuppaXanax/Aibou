using System.Runtime.InteropServices;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Combined 32-DWORD (128-byte) per-draw root constant block uploaded to register <c>b0, space0</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DrawConstantBlock
{
    /// <summary>
    /// Material parameter block (112 bytes / 28 DWORDs).
    /// </summary>
    public MaterialGpuParams Material;

    /// <summary>
    /// Per-draw parameter block (16 bytes / 4 DWORDs).
    /// </summary>
    public DrawGpuParams Draw;
}
