namespace Aibou.Rendering;

/// <summary>
/// Defines well-known root signature parameter slots used by the built-in rendering passes.
/// </summary>
public static class RootSlots
{
    /// <summary>
    /// Root constant buffer slot for per-frame lighting and global illumination parameters (<c>b2, space0</c>).
    /// </summary>
    public const uint LightingCb = 8;
}
