using System.Numerics;

namespace Aibou.Rendering;

internal static class PhysicalColorGradeLut
{
    internal const int Edge = 32;
    internal const int Width = Edge * Edge;
    internal const int Height = Edge;
    private const float MaximumSceneValue = 65504f;
    private static readonly float LogDomain = MathF.Log2(1f + MaximumSceneValue);

    internal static bool IsIdentity(PhysicalColorGrade grade) =>
        grade.Lift == Vector3.Zero &&
        grade.Gamma == Vector3.One &&
        grade.Gain == Vector3.One &&
        grade.RedMixer == new Vector3(1f, 0f, 0f) &&
        grade.GreenMixer == new Vector3(0f, 1f, 0f) &&
        grade.BlueMixer == new Vector3(0f, 0f, 1f) &&
        grade.Contrast == 1f &&
        grade.Saturation == 1f &&
        grade.RedCurve.Length == 0 &&
        grade.GreenCurve.Length == 0 &&
        grade.BlueCurve.Length == 0 &&
        grade.SelectiveGrades.Length == 0;

    internal static int GetSignature(PhysicalColorGrade grade)
    {
        var hash = new HashCode();
        hash.Add(grade.Lift);
        hash.Add(grade.Gamma);
        hash.Add(grade.Gain);
        hash.Add(grade.RedMixer);
        hash.Add(grade.GreenMixer);
        hash.Add(grade.BlueMixer);
        hash.Add(grade.Contrast);
        hash.Add(grade.Saturation);
        AddCurve(ref hash, grade.RedCurve);
        AddCurve(ref hash, grade.GreenCurve);
        AddCurve(ref hash, grade.BlueCurve);
        foreach (PhysicalSelectiveGrade selective in grade.SelectiveGrades)
        {
            hash.Add(selective.HueDegrees);
            hash.Add(selective.HueWidthDegrees);
            hash.Add(selective.MinimumSaturation);
            hash.Add(selective.MaximumSaturation);
            hash.Add(selective.MinimumValue);
            hash.Add(selective.MaximumValue);
            hash.Add(selective.Amount);
            hash.Add(selective.Offset);
            hash.Add(selective.Multiplier);
        }
        return hash.ToHashCode();
    }

    internal static Half[] BuildPixels(PhysicalColorGrade grade)
    {
        ArgumentNullException.ThrowIfNull(grade);
        grade.Validate();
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
                    Vector3 value = grade.ApplyValidated(new Vector3(r, g, b));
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

    private static void AddCurve(ref HashCode hash, PhysicalCurvePoint[] points)
    {
        hash.Add(points.Length);
        foreach (PhysicalCurvePoint point in points)
        {
            hash.Add(point.Input);
            hash.Add(point.Output);
        }
    }
}
