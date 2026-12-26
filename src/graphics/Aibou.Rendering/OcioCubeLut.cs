using System.Globalization;
using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Portable .cube 1D and 3D LUT parser with trilinear sampling; it does not parse OCIO config files.</summary>
public sealed class OcioCubeLut
{
    private const int MaximumDimension = 65;
    private readonly Vector3[] _oneDimensional;
    private readonly Vector3[] _threeDimensional;
    private readonly Vector3 _oneDimensionalInputMinimum;
    private readonly Vector3 _oneDimensionalInputMaximum;
    private readonly Vector3 _threeDimensionalInputMinimum;
    private readonly Vector3 _threeDimensionalInputMaximum;

    private OcioCubeLut(int oneDimensionalSize, int threeDimensionalSize, Vector3 domainMinimum,
        Vector3 domainMaximum, Vector3 oneDimensionalInputMinimum, Vector3 oneDimensionalInputMaximum,
        Vector3 threeDimensionalInputMinimum, Vector3 threeDimensionalInputMaximum,
        Vector3[] oneDimensional, Vector3[] threeDimensional)
    {
        OneDimensionalSize = oneDimensionalSize;
        ThreeDimensionalSize = threeDimensionalSize;
        DomainMinimum = domainMinimum;
        DomainMaximum = domainMaximum;
        _oneDimensionalInputMinimum = oneDimensionalInputMinimum;
        _oneDimensionalInputMaximum = oneDimensionalInputMaximum;
        _threeDimensionalInputMinimum = threeDimensionalInputMinimum;
        _threeDimensionalInputMaximum = threeDimensionalInputMaximum;
        _oneDimensional = oneDimensional;
        _threeDimensional = threeDimensional;
    }

    /// <summary>Number of 1D samples, or zero when absent.</summary>
    public int OneDimensionalSize { get; }
    /// <summary>Cube edge length, or zero when absent.</summary>
    public int ThreeDimensionalSize { get; }
    /// <summary>Input domain minimum.</summary>
    public Vector3 DomainMinimum { get; }
    /// <summary>Input domain maximum.</summary>
    public Vector3 DomainMaximum { get; }

    /// <summary>Loads one- or three-dimensional .cube text. Both stages may be present.</summary>
    public static OcioCubeLut Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        int oneSize = 0;
        int threeSize = 0;
        Vector3 domainMin = Vector3.Zero;
        Vector3 domainMax = Vector3.One;
        Vector3 oneInputMin = Vector3.Zero;
        Vector3 oneInputMax = Vector3.One;
        Vector3 threeInputMin = Vector3.Zero;
        Vector3 threeInputMax = Vector3.One;
        var values = new List<Vector3>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            int comment = line.IndexOf('#', StringComparison.Ordinal);
            if (comment >= 0)
            {
                line = line[..comment];
            }
            string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0 || tokens[0].Equals("TITLE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (tokens[0].Equals("LUT_1D_SIZE", StringComparison.OrdinalIgnoreCase))
            {
                oneSize = ParseSize(tokens, "LUT_1D_SIZE");
                continue;
            }
            if (tokens[0].Equals("LUT_3D_SIZE", StringComparison.OrdinalIgnoreCase))
            {
                threeSize = ParseSize(tokens, "LUT_3D_SIZE");
                continue;
            }
            if (tokens[0].Equals("DOMAIN_MIN", StringComparison.OrdinalIgnoreCase))
            {
                domainMin = ParseVector(tokens, "DOMAIN_MIN");
                continue;
            }
            if (tokens[0].Equals("DOMAIN_MAX", StringComparison.OrdinalIgnoreCase))
            {
                domainMax = ParseVector(tokens, "DOMAIN_MAX");
                continue;
            }
            if (tokens[0].Equals("LUT_1D_INPUT_RANGE", StringComparison.OrdinalIgnoreCase))
            {
                (float minimum, float maximum) = ParseInputRange(tokens, "LUT_1D_INPUT_RANGE");
                oneInputMin = new Vector3(minimum);
                oneInputMax = new Vector3(maximum);
                continue;
            }
            if (tokens[0].Equals("LUT_3D_INPUT_RANGE", StringComparison.OrdinalIgnoreCase))
            {
                (float minimum, float maximum) = ParseInputRange(tokens, "LUT_3D_INPUT_RANGE");
                threeInputMin = new Vector3(minimum);
                threeInputMax = new Vector3(maximum);
                continue;
            }
            if (tokens.Length != 3)
            {
                throw new FormatException($"Invalid .cube sample line '{line}'.");
            }
            values.Add(new Vector3(ParseFloat(tokens[0]), ParseFloat(tokens[1]), ParseFloat(tokens[2])));
        }

        if (oneSize == 0 && threeSize == 0)
        {
            throw new FormatException("The .cube LUT must declare LUT_1D_SIZE or LUT_3D_SIZE.");
        }
        if (domainMax.X <= domainMin.X || domainMax.Y <= domainMin.Y || domainMax.Z <= domainMin.Z)
        {
            throw new FormatException("The .cube input domain maximum must exceed its minimum on every channel.");
        }
        if (oneInputMax.X <= oneInputMin.X || threeInputMax.X <= threeInputMin.X)
        {
            throw new FormatException("The .cube LUT input-range maximum must exceed its minimum.");
        }
        int oneCount = oneSize;
        int threeCount;
        try
        {
            threeCount = checked(threeSize * threeSize * threeSize);
        }
        catch (OverflowException exception)
        {
            throw new FormatException("The .cube 3D LUT is too large.", exception);
        }
        if (oneSize > MaximumDimension || threeSize > MaximumDimension ||
            values.Count != oneCount + threeCount)
        {
            throw new FormatException("The .cube LUT has unsupported dimensions or an incorrect sample count.");
        }
        Vector3[] one = values.Take(oneCount).ToArray();
        Vector3[] three = values.Skip(oneCount).ToArray();
        return new OcioCubeLut(oneSize, threeSize, domainMin, domainMax,
            oneInputMin, oneInputMax, threeInputMin, threeInputMax, one, three);
    }

    /// <summary>Samples the parsed LUT using trilinear interpolation.</summary>
    public Vector3 Apply(Vector3 color)
    {
        color = new Vector3(
            Normalize(color.X, DomainMinimum.X, DomainMaximum.X),
            Normalize(color.Y, DomainMinimum.Y, DomainMaximum.Y),
            Normalize(color.Z, DomainMinimum.Z, DomainMaximum.Z));
        if (_oneDimensional.Length != 0)
        {
            color = Normalize(color, _oneDimensionalInputMinimum, _oneDimensionalInputMaximum);
            color = new Vector3(Sample1D(color.X, 0), Sample1D(color.Y, 1), Sample1D(color.Z, 2));
            color = Vector3.Clamp(color, Vector3.Zero, Vector3.One);
        }
        if (_threeDimensional.Length == 0)
        {
            return color;
        }

        color = Normalize(color, _threeDimensionalInputMinimum, _threeDimensionalInputMaximum);
        int size = ThreeDimensionalSize;
        float px = color.X * (size - 1);
        float py = color.Y * (size - 1);
        float pz = color.Z * (size - 1);
        int x0 = (int)px;
        int y0 = (int)py;
        int z0 = (int)pz;
        int x1 = Math.Min(x0 + 1, size - 1);
        int y1 = Math.Min(y0 + 1, size - 1);
        int z1 = Math.Min(z0 + 1, size - 1);
        float tx = px - x0;
        float ty = py - y0;
        float tz = pz - z0;
        Vector3 c00 = Vector3.Lerp(Sample3D(x0, y0, z0), Sample3D(x1, y0, z0), tx);
        Vector3 c10 = Vector3.Lerp(Sample3D(x0, y1, z0), Sample3D(x1, y1, z0), tx);
        Vector3 c01 = Vector3.Lerp(Sample3D(x0, y0, z1), Sample3D(x1, y0, z1), tx);
        Vector3 c11 = Vector3.Lerp(Sample3D(x0, y1, z1), Sample3D(x1, y1, z1), tx);
        return Vector3.Lerp(Vector3.Lerp(c00, c10, ty), Vector3.Lerp(c01, c11, ty), tz);
    }

    private float Sample1D(float value, int channel)
    {
        int last = OneDimensionalSize - 1;
        float position = value * last;
        int left = (int)position;
        int right = Math.Min(left + 1, last);
        float amount = position - left;
        Vector3 a = _oneDimensional[left];
        Vector3 b = _oneDimensional[right];
        return channel switch
        {
            0 => float.Lerp(a.X, b.X, amount),
            1 => float.Lerp(a.Y, b.Y, amount),
            _ => float.Lerp(a.Z, b.Z, amount)
        };
    }

    private Vector3 Sample3D(int red, int green, int blue) =>
        _threeDimensional[(blue * ThreeDimensionalSize + green) * ThreeDimensionalSize + red];

    private static float Normalize(float value, float minimum, float maximum) =>
        Math.Clamp((value - minimum) / (maximum - minimum), 0f, 1f);

    private static int ParseSize(string[] tokens, string directive)
    {
        if (tokens.Length != 2 || !int.TryParse(tokens[1], NumberStyles.None, CultureInfo.InvariantCulture, out int size) ||
            size < 2 || size > MaximumDimension)
        {
            throw new FormatException($"Invalid {directive} declaration.");
        }
        return size;
    }

    private static Vector3 ParseVector(string[] tokens, string directive)
    {
        if (tokens.Length != 4)
        {
            throw new FormatException($"Invalid {directive} declaration.");
        }
        return new Vector3(ParseFloat(tokens[1]), ParseFloat(tokens[2]), ParseFloat(tokens[3]));
    }

    private static (float Minimum, float Maximum) ParseInputRange(string[] tokens, string directive)
    {
        if (tokens.Length != 3)
        {
            throw new FormatException($"Invalid {directive} declaration.");
        }
        float minimum = ParseFloat(tokens[1]);
        float maximum = ParseFloat(tokens[2]);
        if (maximum <= minimum)
        {
            throw new FormatException($"{directive} maximum must exceed its minimum.");
        }
        return (minimum, maximum);
    }

    private static Vector3 Normalize(Vector3 value, Vector3 minimum, Vector3 maximum) =>
        new(Normalize(value.X, minimum.X, maximum.X),
            Normalize(value.Y, minimum.Y, maximum.Y),
            Normalize(value.Z, minimum.Z, maximum.Z));

    private static float ParseFloat(string value)
    {
        if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result) ||
            !float.IsFinite(result))
        {
            throw new FormatException($"Invalid finite float value '{value}' in .cube LUT.");
        }
        return result;
    }
}
