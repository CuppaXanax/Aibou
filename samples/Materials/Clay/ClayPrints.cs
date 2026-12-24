using System;
using System.Threading.Tasks;

namespace Aibou.Samples.Materials;

internal static class ClayPrints
{
    public const int Size = 1024;

    private const double Tau = Math.PI * 2;

    private readonly struct Print
    {
        public readonly double X, Y, A, B, Spacing, Pressure, Style;
        public readonly double CosAngle, SinAngle, SinStyle, CosStyle;
        public readonly double ExtentX, ExtentY;

        public Print(double x, double y, double a, double b, double angle, double spacing, double pressure, double style)
        {
            X = x * Size;
            Y = y * Size;
            A = a;
            B = b;
            Spacing = spacing;
            Pressure = pressure;
            Style = style;
            CosAngle = Math.Cos(angle);
            SinAngle = Math.Sin(angle);
            SinStyle = Math.Sin(style);
            CosStyle = Math.Cos(style);

            double c = CosAngle;
            double s = SinAngle;
            ExtentX = 1.18 * Math.Sqrt(a * a * c * c + b * b * s * s);
            ExtentY = 1.18 * Math.Sqrt(a * a * s * s + b * b * c * c);
        }
    }

    public static byte[] Generate()
    {
        Print[] prints =
        [
            new(0.16, 0.18, 166, 206, -0.48, 6.2, 0.78, 0.4),
            new(0.48, 0.31, 189, 228, 0.34, 7.0, 0.94, 1.7),
            new(0.83, 0.22, 154, 193, -0.18, 5.8, 0.70, 2.9),
            new(0.29, 0.70, 190, 228, 0.58, 6.7, 0.88, 4.1),
            new(0.69, 0.77, 174, 211, -0.39, 6.0, 0.82, 5.2),
            new(0.99, 0.57, 135, 176, 0.16, 7.3, 0.74, 6.3),
            new(0.66, 0.08, 125, 179, 1.07, 7.8, 0.94, 3.4),
            new(0.54, 0.56, 131, 202, -1.1, 6.4, 0.61, 4.4)
        ];
        byte[] pixels = new byte[Size * Size * 4];
        double[] rowDy = new double[Size * prints.Length];
        for (int y = 0; y < Size; y++)
        {
            double py = y + 0.5;
            for (int i = 0; i < prints.Length; i++)
            {
                Print p = prints[i];
                double dy = Wrap(py - p.Y, Size);
                rowDy[y * prints.Length + i] = Math.Abs(dy) <= p.ExtentY ? dy : Size;
            }
        }

        Parallel.For(0, Size, y =>
        {
            int rowOffset = y * prints.Length;
            for (int x = 0; x < Size; x++)
            {
                double px = x + 0.5;
                double largeNoise = Noise(x, y, 5, 0x39A7);
                double midNoise = Noise(x, y, 13, 0xA153);
                double fineNoise = Noise(x, y, 37, 0x5C29);
                double pores = Noise(x, y, 156, 0x19AE);
                double crumbs = Noise(x, y, 293, 0xC710);
                double tooth = Noise(x, y, 68, 0x894F);
                double baseHeight = 139 + largeNoise * 12 + midNoise * 7 + fineNoise * 4;
                double basePolish = 42 + midNoise * 22;
                double heightSum = 0, polishSum = 0, weightSum = 0, smear = 0;

                for (int i = 0; i < prints.Length; i++)
                {
                    double dy = rowDy[rowOffset + i];
                    if (dy == Size)
                    {
                        continue;
                    }

                    Print p = prints[i];
                    double dx = Wrap(px - p.X, Size);
                    if (Math.Abs(dx) > p.ExtentX)
                    {
                        continue;
                    }

                    double u = dx * p.CosAngle + dy * p.SinAngle;
                    double v = -dx * p.SinAngle + dy * p.CosAngle;
                    double ellipseV = v * 0.86;
                    double normalized = Math.Sqrt((u / p.A) * (u / p.A) + (v / p.B) * (v / p.B));
                    if (normalized > 1.18)
                    {
                        continue;
                    }

                    double theta = Math.Atan2(ellipseV, u);
                    double edge = 1
                        + 0.045 * Math.Sin(theta * 5 + p.Style)
                        + 0.025 * Math.Sin(theta * 9 - p.Style * 1.3)
                        + 0.018 * Math.Sin(theta * 3 + p.Style * 0.7);
                    double coverage = SmoothStep(1.08, 0.76, normalized / edge);
                    if (coverage <= 0.001)
                    {
                        continue;
                    }

                    // A tool pass flattens both pores and ridges, pushing a lip of clay to one side.
                    double cross = v - 35 * p.CosStyle - .22 * u + .0017 * u * u + 8 * midNoise;
                    double stroke = Math.Abs(cross) / (31 + 38 * largeNoise) + u * u / 33000;
                    double wear = SmoothStep(1.15, .78, stroke);
                    double lip = SmoothStep(.19, 0, Math.Abs(stroke - 1.08)) * SmoothStep(-10, 20, cross);

                    // Leave short, open arcs rather than a complete whorl at every contact.
                    double phase = u + (.0025 + .0014 * p.SinStyle) * v * v + 15 * Math.Sin(.017 * v + p.Style)
                        + 8 * midNoise + 4 * fineNoise + 1.8 * tooth + .9 * pores;
                    double remaining = SmoothStep(.42, .78, .6 * fineNoise + .4 * tooth) * (1 - wear);
                    double ridge = Math.Cos(Tau * phase / p.Spacing) * remaining;

                    double pressure = p.Pressure * coverage * (1 - wear * 0.35) * (.61 + .68 * fineNoise);
                    double height = 155 + 42 * ridge - pressure * 23 + lip * 26;
                    double polish = 28 + pressure * 81 + ridge * 62 + midNoise * 45 + wear * 56 + 74 * (pores - .5);
                    double weight = coverage * (0.72 + p.Pressure * 0.28);
                    heightSum += height * weight;
                    polishSum += polish * weight;
                    weightSum += weight;
                    smear = Math.Max(smear, coverage * wear);
                }

                double blend = Math.Min(weightSum, 1);
                double heightValue = weightSum > 0
                    ? baseHeight * (1 - blend) + heightSum / weightSum * blend
                    : baseHeight;
                double polishValue = basePolish * (1 - blend) + (weightSum > 0 ? polishSum / weightSum : 0) * blend;
                double grain = (HashNoise(x, y, 0x1D3B) - 0.5) * 16;
                int output = (y * Size + x) * 4;
                pixels[output] = ToByte(heightValue + grain * 0.35);
                pixels[output + 1] = ToByte(polishValue + fineNoise * 15 + grain * 0.25);
                pixels[output + 2] = ToByte(23 + smear * 176 + largeNoise * 14 + fineNoise * 9);
                double grainDepth = (.5 + fineNoise) * (1 - .82 * smear);
                pixels[output + 3] = ToByte(128 + grainDepth * (108 * (pores - .5) + 78 * (crumbs - .5) + grain));
            }
        });

        return pixels;
    }

    private static double Wrap(double value, double period)
    {
        if (value > period * 0.5)
        {
            value -= period;
        }
        else if (value < -period * 0.5)
        {
            value += period;
        }
        return value;
    }

    private static double SmoothStep(double edge0, double edge1, double value)
    {
        double t = Clamp((value - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
    private static byte ToByte(double value) => (byte)Clamp(value + 0.5, 0, 255);

    private static double Noise(int x, int y, int cells, int seed)
    {
        double fx = (double)x * cells / Size, fy = (double)y * cells / Size;
        int ix = (int)fx, iy = (int)fy;
        double tx = fx - ix, ty = fy - iy;
        tx = tx * tx * (3 - 2 * tx);
        ty = ty * ty * (3 - 2 * ty);
        double a = Lattice(ix, iy, cells, seed), b = Lattice(ix + 1, iy, cells, seed);
        double c = Lattice(ix, iy + 1, cells, seed), d = Lattice(ix + 1, iy + 1, cells, seed);
        return Lerp(Lerp(a, b, tx), Lerp(c, d, tx), ty);
    }

    private static double Lattice(int x, int y, int period, int seed)
    {
        x %= period;
        y %= period;
        if (x < 0)
        {
            x += period;
        }
        if (y < 0)
        {
            y += period;
        }
        return HashNoise(x, y, seed);
    }

    private static double HashNoise(int x, int y, int seed)
    {
        unchecked
        {
            uint n = (uint)x * 0x8DA6B343u ^ (uint)y * 0xD8163841u ^ (uint)seed * 0xCB1AB31Fu;
            n ^= n >> 16;
            n *= 0x7FEB352Du;
            n ^= n >> 15;
            n *= 0x846CA68Bu;
            n ^= n >> 16;
            return (n & 0x00FFFFFFu) / 16777215.0;
        }
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
