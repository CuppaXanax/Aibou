using System.Numerics;

namespace Aibou.Drawing.Software;

/// <summary>Reusable separable Lanczos-3 reduction plan with owned floating-point scratch.
/// Instances cannot be shared across concurrent reductions.</summary>
public sealed class SoftwareLanczos
{
    private readonly Axis _x;
    private readonly Axis _y;
    private readonly Vector4[] _scratch;

    /// <summary>Prepares pixel-center weights for the given source and equal or smaller destination.</summary>
    public SoftwareLanczos(int sourceWidth, int sourceHeight, int width, int height)
    {
        _x = new(sourceWidth, width);
        _y = new(sourceHeight, height);
        _scratch = new Vector4[checked(width * sourceHeight)];
    }

    /// <summary>Filters in linear premultiplied light, converting formats at the boundaries.
    /// The inputs may overlap. Both images are borrowed only for this call.</summary>
    public void Downsample(SoftwareDrawingImage source, SoftwareDrawingImage destination)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        source.ThrowIfDisposed();
        destination.ThrowIfDisposed();
        if (source.Width != _x.Source || source.Height != _y.Source ||
            destination.Width != _x.Size || destination.Height != _y.Size)
        {
            throw new ArgumentException("Image dimensions do not match the prepared plan.");
        }

        int inputBytes = SoftwareDrawingImage.BytesPerPixel(source.PixelFormat);
        int outputBytes = SoftwareDrawingImage.BytesPerPixel(destination.PixelFormat);
        for (int y = 0; y < source.Height; y++)
        {
            ReadOnlySpan<byte> row = source.Buffer.Span[(y * source.RowStrideBytes)..];
            for (int x = 0; x < destination.Width; x++)
            {
                Vector4 value = default;
                int index = _x.Starts[x];
                foreach (float weight in _x.Weights[x])
                {
                    DrawingColor color = SoftwarePixelCodec.Read(row[(index++ * inputBytes)..],
                        source.PixelFormat, source.AlphaMode).ToPremultiplied();
                    value += new Vector4(color.R, color.G, color.B, color.A) * weight;
                }

                _scratch[y * destination.Width + x] = value;
            }
        }

        for (int y = 0; y < destination.Height; y++)
        {
            Span<byte> row = destination.Buffer.Span[(y * destination.RowStrideBytes)..];
            for (int x = 0; x < destination.Width; x++)
            {
                Vector4 value = default;
                int index = _y.Starts[y] * destination.Width + x;
                foreach (float weight in _y.Weights[y])
                {
                    value += _scratch[index] * weight;
                    index += destination.Width;
                }

                // Preserve signed lobes through both passes; only project back to valid RGBA here.
                DrawingColor result = value.W <= .5f / 255 ? default :
                    new DrawingColor(value.X / value.W, value.Y / value.W, value.Z / value.W, value.W);
                SoftwarePixelCodec.Write(result, row[(x * outputBytes)..], destination.PixelFormat, destination.AlphaMode);
            }
        }
    }

    private sealed class Axis
    {
        internal readonly int Source;
        internal readonly int Size;
        internal readonly int[] Starts;
        internal readonly float[][] Weights;

        internal Axis(int source, int size)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(size, source);
            Source = source;
            Size = size;
            Starts = new int[size];
            Weights = new float[size][];
            double scale = (double)source / size;
            for (int i = 0; i < size; i++)
            {
                double center = (i + .5) * scale - .5;
                int first = Starts[i] = (int)Math.Max(0, Math.Ceiling(center - 3 * scale));
                int last = (int)Math.Min(source - 1, Math.Floor(center + 3 * scale));
                float[] taps = Weights[i] = new float[last - first + 1];
                double total = 0;
                for (int j = first; j <= last; j++)
                {
                    double distance = (j - center) / scale;
                    double weight = Sinc(distance) * Sinc(distance / 3);
                    total += weight;
                    taps[j - first] = (float)weight;
                }

                for (int j = 0; j < taps.Length; j++)
                {
                    taps[j] /= (float)total;
                }
            }
        }

        private static double Sinc(double x) => x == 0 ? 1 : double.SinPi(x) / (Math.PI * x);
    }
}
