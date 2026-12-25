using System.Globalization;
using System.Numerics;

namespace Aibou.Rendering;

/// <summary>A linear monochrome cookie or normalized LM-63 Type C candela distribution.</summary>
public sealed class LightProfile
{
    private readonly float[] _samples;
    private readonly float[]? _verticalAngles;
    private readonly float[]? _horizontalAngles;

    /// <summary>Creates a linear monochrome cookie by copying its row-major samples.</summary>
    /// <param name="width">The number of texels in each row.</param>
    /// <param name="height">The number of rows.</param>
    /// <param name="samples">Finite, non-negative linear values, in row-major order.</param>
    public LightProfile(int width, int height, ReadOnlySpan<float> samples)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int sampleCount;
        try
        {
            sampleCount = checked(width * height);
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The cookie dimensions are too large.");
        }

        if (samples.Length != sampleCount)
        {
            throw new ArgumentException("The sample count must equal width times height.", nameof(samples));
        }

        for (int i = 0; i < samples.Length; i++)
        {
            if (!float.IsFinite(samples[i]) || samples[i] < 0.0f)
            {
                throw new ArgumentOutOfRangeException(nameof(samples), "Cookie samples must be finite and non-negative.");
            }
        }

        Width = width;
        Height = height;
        _samples = samples.ToArray();
    }

    private LightProfile(float[] verticalAngles, float[] horizontalAngles, float[] normalizedCandela)
    {
        _verticalAngles = verticalAngles;
        _horizontalAngles = horizontalAngles;
        _samples = normalizedCandela;
        Width = verticalAngles.Length;
        Height = horizontalAngles.Length;
        IsIes = true;
    }

    /// <summary>Gets the source profile width, or the vertical-angle count for an IES profile.</summary>
    public int Width { get; }

    /// <summary>Gets the source profile height, or the horizontal-angle count for an IES profile.</summary>
    public int Height { get; }

    /// <summary>Gets whether this profile was parsed from an LM-63 Type C photometric file.</summary>
    public bool IsIes { get; }

    /// <summary>
    /// Samples the profile. Cookies use clamped normalized texture coordinates; IES profiles
    /// use U as azimuth from 0 to 360 degrees and V as polar angle from 0 to 180 degrees.
    /// Cookie coordinates are top-left-origin; IES azimuth zero points along +Z and increases
    /// toward +X, while the IES polar axis is -Y.
    /// IES values are normalized so the peak candela is one.
    /// </summary>
    public float Sample(float u, float v)
    {
        if (!float.IsFinite(u) || !float.IsFinite(v))
        {
            throw new ArgumentOutOfRangeException(nameof(u), "Sample coordinates must be finite.");
        }

        return IsIes
            ? SampleIes(WrapUnit(u) * 360.0f, Math.Clamp(v, 0.0f, 1.0f) * 180.0f)
            : SampleCookie(u, v);
    }

    /// <summary>
    /// Samples an IES profile from a local direction. Polar angle is measured from -Y;
    /// azimuth zero points along +Z and increases toward +X. The input need not be normalized.
    /// </summary>
    public float SampleDirection(Vector3 localDirection)
    {
        if (!float.IsFinite(localDirection.X) || !float.IsFinite(localDirection.Y)
            || !float.IsFinite(localDirection.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(localDirection), "Direction must be finite and non-zero.");
        }

        float scale = Math.Max(MathF.Abs(localDirection.X), Math.Max(MathF.Abs(localDirection.Y), MathF.Abs(localDirection.Z)));
        if (scale <= 0.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(localDirection), "Direction must be finite and non-zero.");
        }

        Vector3 scaledDirection = localDirection / scale;
        float inverseLength = 1.0f / scaledDirection.Length();
        float y = Math.Clamp(-scaledDirection.Y * inverseLength, -1.0f, 1.0f);
        float theta = MathF.Acos(y) * (180.0f / MathF.PI);
        float phi = MathF.Atan2(scaledDirection.X, scaledDirection.Z) * (1.0f / (2.0f * MathF.PI));
        return Sample(phi, theta / 180.0f);
    }

    /// <summary>
    /// Parses an LM-63 IES file using Type C photometry and no external tilt table.
    /// The returned candela values are normalized relative to the file's peak candela.
    /// </summary>
    /// <exception cref="FormatException">The file is malformed or uses unsupported photometry.</exception>
    public static LightProfile ParseIes(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = text.Split('\n');
        int tiltLine = -1;
        string tilt = string.Empty;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (!line.StartsWith("TILT", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0)
            {
                throw new FormatException("Malformed LM-63 TILT record; expected TILT=NONE.");
            }

            tilt = line[(equals + 1)..].Trim();
            tiltLine = i;
            break;
        }

        if (tiltLine < 0)
        {
            throw new FormatException("LM-63 TILT record was not found.");
        }

        if (!string.Equals(tilt, "NONE", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException($"Unsupported LM-63 tilt mode '{tilt}'; only TILT=NONE is supported.");
        }

        var tokens = new List<string>();
        for (int i = tiltLine + 1; i < lines.Length; i++)
        {
            string line = lines[i];
            foreach (string token in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                tokens.Add(token);
            }
        }

        var reader = new IesTokenReader(tokens);
        int lampCount = reader.ReadInt("lamp count");
        _ = reader.ReadFloat("lumens per lamp");
        float candelaMultiplier = reader.ReadFloat("candela multiplier");
        int verticalCount = reader.ReadInt("vertical angle count");
        int horizontalCount = reader.ReadInt("horizontal angle count");
        int photometricType = reader.ReadInt("photometric type");
        int unitsType = reader.ReadInt("units type");
        _ = reader.ReadFloat("luminaire width");
        _ = reader.ReadFloat("luminaire length");
        _ = reader.ReadFloat("luminaire height");
        _ = reader.ReadFloat("ballast factor");
        _ = reader.ReadFloat("future use");
        _ = reader.ReadFloat("input watts");

        if (lampCount <= 0)
        {
            throw new FormatException("LM-63 lamp count must be positive.");
        }

        if (photometricType != 1)
        {
            throw new FormatException($"Unsupported LM-63 photometric type {photometricType}; only Type C is supported.");
        }

        if (unitsType is not 1 and not 2)
        {
            throw new FormatException($"Unsupported LM-63 units type {unitsType}; expected 1 (feet) or 2 (metres).");
        }

        if (candelaMultiplier < 0.0f)
        {
            throw new FormatException("LM-63 candela multiplier must be non-negative.");
        }

        if (verticalCount <= 0 || horizontalCount <= 0
            || verticalCount > MaxAngleCount || horizontalCount > MaxAngleCount
            || (long)verticalCount * horizontalCount > MaxCandelaCount)
        {
            throw new FormatException("LM-63 angle counts are invalid or exceed supported limits.");
        }

        var verticalAngles = new float[verticalCount];
        var horizontalAngles = new float[horizontalCount];
        ReadAngles(reader, verticalAngles, "vertical");
        ReadAngles(reader, horizontalAngles, "horizontal");
        ValidateAngles(verticalAngles, "vertical", 180.0f);
        ValidateAngles(horizontalAngles, "horizontal", 360.0f);
        if (horizontalAngles[0] != 0.0f)
        {
            throw new FormatException("LM-63 horizontal angles must begin at 0 degrees.");
        }

        var candela = new float[checked(verticalCount * horizontalCount)];
        double peakCandela = 0.0;
        for (int h = 0; h < horizontalCount; h++)
        {
            for (int v = 0; v < verticalCount; v++)
            {
                float value = reader.ReadFloat("candela value");
                if (value < 0.0f)
                {
                    throw new FormatException("LM-63 candela values must be non-negative.");
                }

                double scaled = (double)value * candelaMultiplier;
                candela[h * verticalCount + v] = value;
                peakCandela = Math.Max(peakCandela, scaled);
            }
        }

        if (!reader.AtEnd)
        {
            throw new FormatException("Unexpected trailing data after LM-63 candela values.");
        }

        if (peakCandela > 0.0)
        {
            for (int i = 0; i < candela.Length; i++)
            {
                candela[i] = (float)(((double)candela[i] * candelaMultiplier) / peakCandela);
            }
        }
        else
        {
            Array.Clear(candela, 0, candela.Length);
        }

        return new LightProfile(verticalAngles, horizontalAngles, candela);
    }

    /// <summary>
    /// Bakes a row-major grid, sampling each texel at its center. Cookie output preserves
    /// top-left-origin UVs; IES output maps U to azimuth (zero along +Z, increasing toward +X)
    /// and V to polar angle (zero along -Y, 180 degrees along +Y).
    /// </summary>
    internal void Bake(Span<float> destination, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int required;
        try
        {
            required = checked(width * height);
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The bake dimensions are too large.");
        }

        if (destination.Length < required)
        {
            throw new ArgumentException("Destination must contain at least width times height samples.", nameof(destination));
        }

        for (int y = 0; y < height; y++)
        {
            float v = (y + 0.5f) / height;
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                destination[y * width + x] = Sample(u, v);
            }
        }
    }

    private const int MaxAngleCount = 4096;
    private const long MaxCandelaCount = 16 * 1024 * 1024;

    private float SampleCookie(float u, float v)
    {
        float x = Math.Clamp(Math.Clamp(u, 0.0f, 1.0f) * Width - 0.5f, 0.0f, Width - 1);
        float y = Math.Clamp(Math.Clamp(v, 0.0f, 1.0f) * Height - 0.5f, 0.0f, Height - 1);
        int x0 = (int)MathF.Floor(x);
        int y0 = (int)MathF.Floor(y);
        int x1 = Math.Min(x0 + 1, Width - 1);
        int y1 = Math.Min(y0 + 1, Height - 1);
        float tx = x - x0;
        float ty = y - y0;
        float top = Lerp(_samples[y0 * Width + x0], _samples[y0 * Width + x1], tx);
        float bottom = Lerp(_samples[y1 * Width + x0], _samples[y1 * Width + x1], tx);
        return Lerp(top, bottom, ty);
    }

    private float SampleIes(float azimuthDegrees, float verticalDegrees)
    {
        float foldedAzimuth = FoldAzimuth(azimuthDegrees);
        (int h0, int h1, float ht) = FindHorizontalInterval(foldedAzimuth);
        (int v0, int v1, float vt) = FindInterval(_verticalAngles!, verticalDegrees);
        float top = Lerp(_samples[h0 * Width + v0], _samples[h0 * Width + v1], vt);
        float bottom = Lerp(_samples[h1 * Width + v0], _samples[h1 * Width + v1], vt);
        return Lerp(top, bottom, ht);
    }

    private float FoldAzimuth(float azimuthDegrees)
    {
        float last = _horizontalAngles![^1];
        if (_horizontalAngles.Length == 1)
        {
            return 0.0f;
        }

        if (last <= 90.0f)
        {
            float quadrant = azimuthDegrees % 180.0f;
            return quadrant <= 90.0f ? quadrant : 180.0f - quadrant;
        }

        if (last <= 180.0f)
        {
            float fullTurn = azimuthDegrees % 360.0f;
            return fullTurn <= 180.0f ? fullTurn : 360.0f - fullTurn;
        }

        return azimuthDegrees % 360.0f;
    }

    private (int First, int Second, float Amount) FindHorizontalInterval(float azimuth)
    {
        float[] angles = _horizontalAngles!;
        if (angles.Length == 1 || azimuth <= angles[0])
        {
            return (0, 0, 0.0f);
        }

        if (azimuth >= angles[^1])
        {
            if (angles[^1] >= 360.0f || angles[^1] <= 180.0f)
            {
                return (angles.Length - 1, angles.Length - 1, 0.0f);
            }

            float wrapAmount = (azimuth - angles[^1]) / (360.0f - angles[^1] + angles[0]);
            return (angles.Length - 1, 0, Math.Clamp(wrapAmount, 0.0f, 1.0f));
        }

        return FindInterval(angles, azimuth);
    }

    private static (int First, int Second, float Amount) FindInterval(float[] angles, float value)
    {
        if (value <= angles[0])
        {
            return (0, 0, 0.0f);
        }

        if (value >= angles[^1])
        {
            int last = angles.Length - 1;
            return (last, last, 0.0f);
        }

        int upper = Array.BinarySearch(angles, value);
        if (upper >= 0)
        {
            return (upper, upper, 0.0f);
        }

        upper = ~upper;
        int lower = upper - 1;
        float amount = (value - angles[lower]) / (angles[upper] - angles[lower]);
        return (lower, upper, amount);
    }

    private static void ReadAngles(IesTokenReader reader, float[] angles, string name)
    {
        for (int i = 0; i < angles.Length; i++)
        {
            angles[i] = reader.ReadFloat($"{name} angle");
        }
    }

    private static void ValidateAngles(float[] angles, string name, float maximum)
    {
        for (int i = 0; i < angles.Length; i++)
        {
            if (angles[i] < 0.0f || angles[i] > maximum
                || (i > 0 && angles[i] <= angles[i - 1]))
            {
                throw new FormatException($"LM-63 {name} angles must be strictly increasing within [0, {maximum}] degrees.");
            }
        }
    }

    private static float WrapUnit(float value)
    {
        float wrapped = value - MathF.Floor(value);
        return wrapped == 1.0f ? 0.0f : wrapped;
    }

    private static float Lerp(float a, float b, float amount) => a + (b - a) * amount;

    private sealed class IesTokenReader(List<string> tokens)
    {
        private int _position;

        public bool AtEnd => _position == tokens.Count;

        public int ReadInt(string field)
        {
            string token = ReadToken(field);
            if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                throw new FormatException($"Invalid LM-63 {field} '{token}'.");
            }

            return value;
        }

        public float ReadFloat(string field)
        {
            string token = ReadToken(field);
            if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                || !float.IsFinite(value))
            {
                throw new FormatException($"Invalid LM-63 {field} '{token}'.");
            }

            return value;
        }

        private string ReadToken(string field)
        {
            if (_position >= tokens.Count)
            {
                throw new FormatException($"LM-63 data ended while reading {field}.");
            }

            return tokens[_position++];
        }
    }
}
