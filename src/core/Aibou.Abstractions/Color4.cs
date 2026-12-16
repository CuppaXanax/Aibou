using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Core.Math;

/// <summary>Stores four floating-point red, green, blue, and alpha color channels.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct Color4(float r, float g, float b, float a = 1f)
{
    /// <summary>The r.</summary>
    public readonly float R = r;
    /// <summary>The g.</summary>
    public readonly float G = g;
    /// <summary>The b.</summary>
    public readonly float B = b;
    /// <summary>The a.</summary>
    public readonly float A = a;

    /// <summary>Gets the white.</summary>
    public static Color4 White => new(1f, 1f, 1f, 1f);
    /// <summary>Gets the black.</summary>
    public static Color4 Black => new(0f, 0f, 0f, 1f);
    /// <summary>Gets the cornflower blue.</summary>
    public static Color4 CornflowerBlue => new(0.12f, 0.22f, 0.42f, 1f);
    /// <summary>Gets the transparent.</summary>
    public static Color4 Transparent => new(0f, 0f, 0f, 0f);

    /// <summary>Converts this instance to vector 4.</summary>
    public Vector4 ToVector4() => new(R, G, B, A);
}
