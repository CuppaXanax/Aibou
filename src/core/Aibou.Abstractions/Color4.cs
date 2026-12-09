using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Core.Math;

[StructLayout(LayoutKind.Sequential)]
public readonly struct Color4(float r, float g, float b, float a = 1f)
{
    public readonly float R = r;
    public readonly float G = g;
    public readonly float B = b;
    public readonly float A = a;

    public static Color4 White => new(1f, 1f, 1f, 1f);
    public static Color4 Black => new(0f, 0f, 0f, 1f);
    public static Color4 CornflowerBlue => new(0.12f, 0.22f, 0.42f, 1f);
    public static Color4 Transparent => new(0f, 0f, 0f, 0f);

    public Vector4 ToVector4() => new(R, G, B, A);
}
