using System.Runtime.InteropServices;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Combined 40-DWORD (160-byte) per-draw root constant block uploaded to register <c>b0, space0</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DrawConstantBlock
{
    /// <summary>
    /// Material parameter block (128 bytes / 32 DWORDs).
    /// </summary>
    public MaterialGpuParams Material;

    /// <summary>
    /// Per-draw parameter block (32 bytes / 8 DWORDs).
    /// </summary>
    public DrawGpuParams Draw;
}
