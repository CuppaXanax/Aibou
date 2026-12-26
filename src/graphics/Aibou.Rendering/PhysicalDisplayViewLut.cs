using System.Numerics;

namespace Aibou.Rendering;

internal static class PhysicalDisplayViewLut
{
    internal const int Edge = 64;
    internal const int Width = Edge * Edge;
    internal const int Height = Edge + 1;
    private const float MaximumSceneValue = 65504f;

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
        // Preserve the cube's own input domain instead of spending most samples above SDR white.
        int bounds = Edge * Width * 4;
        for (int channel = 0; channel < 3; channel++)
        {
            pixels[bounds + channel] = ToHalf(lut.DomainMinimum[channel]);
            pixels[bounds + 4 + channel] = ToHalf(lut.DomainMaximum[channel]);
        }
        Vector3 step = (lut.DomainMaximum - lut.DomainMinimum) / (Edge - 1);
        for (int blue = 0; blue < Edge; blue++)
        {
            float b = lut.DomainMinimum.Z + blue * step.Z;
            for (int green = 0; green < Edge; green++)
            {
                float g = lut.DomainMinimum.Y + green * step.Y;
                for (int red = 0; red < Edge; red++)
                {
                    float r = lut.DomainMinimum.X + red * step.X;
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

    private static Half ToHalf(float value) =>
        (Half)Math.Clamp(value, -MaximumSceneValue, MaximumSceneValue);
}
