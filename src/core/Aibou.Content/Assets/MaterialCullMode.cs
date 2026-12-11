namespace Aibou.Content.Assets;

/// <summary>
/// Specifies triangle face culling for a material asset.
/// </summary>
public enum MaterialCullMode : byte
{
    /// <summary>
    /// Disables triangle culling so both front and back faces are rendered.
    /// </summary>
    None = 0,

    /// <summary>
    /// Culls back-facing triangles.
    /// </summary>
    Back = 1,

    /// <summary>
    /// Culls front-facing triangles.
    /// </summary>
    Front = 2
}
