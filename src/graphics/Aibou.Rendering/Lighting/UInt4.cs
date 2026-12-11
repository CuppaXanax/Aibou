using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Represents a four-component unsigned 32-bit integer vector matching HLSL <c>uint4</c> and WGSL <c>vec4&lt;u32&gt;</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct UInt4
{
    /// <summary>Gets or sets the X component.</summary>
    public uint X;

    /// <summary>Gets or sets the Y component.</summary>
    public uint Y;

    /// <summary>Gets or sets the Z component.</summary>
    public uint Z;

    /// <summary>Gets or sets the W component.</summary>
    public uint W;

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt4"/> struct.
    /// </summary>
    public UInt4(uint x, uint y, uint z, uint w)
    {
        X = x;
        Y = y;
        Z = z;
        W = w;
    }
}
