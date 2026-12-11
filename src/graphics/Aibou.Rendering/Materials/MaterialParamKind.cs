namespace Aibou.Rendering.Materials;

/// <summary>
/// Categorizes the storage target of a resolved <see cref="MaterialParamId"/>.
/// </summary>
public enum MaterialParamKind : byte
{
    /// <summary>
    /// Uninitialized or invalid parameter identifier.
    /// </summary>
    None = 0,

    /// <summary>
    /// Single 32-bit floating-point scalar inside <see cref="MaterialGpuParams"/>.
    /// </summary>
    Scalar = 1,

    /// <summary>
    /// Four-component <see cref="System.Numerics.Vector4"/> color or vector inside <see cref="MaterialGpuParams"/>.
    /// </summary>
    Color = 2,

    /// <summary>
    /// Single 32-bit floating-point scalar inside <see cref="MaterialCustomArray"/> (indices 0..15).
    /// </summary>
    CustomScalar = 3,

    /// <summary>
    /// Four-component <see cref="System.Numerics.Vector4"/> row inside <see cref="MaterialCustomArray"/> (rows 0..3).
    /// </summary>
    CustomVector = 4
}
