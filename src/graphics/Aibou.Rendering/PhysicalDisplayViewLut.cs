using System.Numerics;

namespace Aibou.Rendering;

internal static class PhysicalDisplayViewLut
{
    internal const int Edge = 64;
    internal const int Width = Edge * Edge;
    internal const int Height = Edge;
    private const float MaximumSceneValue = 65504f;
    private static readonly float LogDomain = MathF.Log2(1f + MaximumSceneValue);

    internal static Vector3 ApplyToDisplayLinear(OcioCubeLut lut, Vector3 sceneLinear)
    {
        Vector3 srgbSignal = lut.Apply(sceneLinear);
        return new Vector3(
            PhysicalColorScience.DecodeTransfer(srgbSignal.X, PhysicalTransferFunction.Srgb),
            PhysicalColorScience.DecodeTransfer(srgbSignal.Y, PhysicalTransferFunction.Srgb),
            PhysicalColorScience.DecodeTransfer(srgbSignal.Z, PhysicalTransferFunction.Srgb));
    }

    internal static Half[] BuildPixels(OcioCubeLut lut)
    {
        ArgumentNullException.ThrowIfNull(lut);
        var pixels = new Half[checked(Width * Height * 4)];
        for (int blue = 0; blue < Edge; blue++)
        {
            float b = DecodeCoordinate(blue);
            for (int green = 0; green < Edge; green++)
            {
                float g = DecodeCoordinate(green);
                for (int red = 0; red < Edge; red++)
                {
                    float r = DecodeCoordinate(red);
                    Vector3 value = lut.Apply(new Vector3(r, g, b));
                    int pixel = (green * Width + blue * Edge + red) * 4;
                    pixels[pixel] = ToHalf(value.X);
                    pixels[pixel + 1] = ToHalf(value.Y);
                    pixels[pixel + 2] = ToHalf(value.Z);
                    pixels[pixel + 3] = (Half)1f;
                }
            }
        }
        return pixels;
    }

    private static float DecodeCoordinate(int index)
    {
        float encoded = index / (float)(Edge - 1);
        return MathF.Pow(2f, encoded * LogDomain) - 1f;
    }

    private static Half ToHalf(float value) =>
        (Half)Math.Clamp(value, -MaximumSceneValue, MaximumSceneValue);
}
