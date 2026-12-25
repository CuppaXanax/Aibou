using System.Numerics;

namespace Aibou.Rendering.Reference;

/// <summary>Applies a non-destructive, edge-preserving spatial filter to a path film.</summary>
public static class PathFilmDenoiser
{
    /// <summary>
    /// Filters scene-linear CPU beauty using a dilated B-spline kernel guided by the original
    /// first-hit albedo, normal, depth and coverage. Returns a new image; the layers stay ungraded.
    /// </summary>
    public static Vector3[] DenoiseLayers(PathLayers[] layers, int width, int height, int passes = 4)
    {
        ArgumentNullException.ThrowIfNull(layers);
        int count = PathFilm.ValidateDimensions(width, height);
        if (layers.Length != count)
        {
            throw new ArgumentException("Expected one layer record per pixel.", nameof(layers));
        }
        ArgumentOutOfRangeException.ThrowIfNegative(passes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(passes, 6);
        Vector3[] input = Array.ConvertAll(layers, static p => p.Beauty);
        if (passes == 0)
        {
            return input;
        }

        var output = new Vector3[count];
        for (int pass = 0; pass < passes; pass++)
        {
            int stride = 1 << pass;
            Parallel.For(0, height, y =>
            {
                ReadOnlySpan<float> kernel = [1, 4, 6, 4, 1];
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    ref readonly var a = ref layers[i];
                    Vector3 sum = default;
                    float weights = 0;
                    for (int dy = -2; dy <= 2; dy++)
                    {
                        int v = y + dy * stride;
                        if ((uint)v >= (uint)height)
                        {
                            continue;
                        }
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int u = x + dx * stride;
                            if ((uint)u >= (uint)width)
                            {
                                continue;
                            }
                            int j = v * width + u;
                            ref readonly var b = ref layers[j];
                            float depth = (a.Depth - b.Depth) / MathF.Max(.001f, a.Depth + b.Depth);
                            float penalty = 64 * Vector3.DistanceSquared(a.Albedo, b.Albedo)
                                + 32 * Vector3.DistanceSquared(a.Normal, b.Normal)
                                + 3200 * depth * depth + 12 * MathF.Abs(a.Mask - b.Mask);
                            // Only use the color guide after the finest pass has reduced path noise.
                            // It preserves highlights and cast shadows on otherwise continuous surfaces.
                            if (stride > 1)
                            {
                                float contrast = Vector3.DistanceSquared(input[i], input[j])
                                    / (.0001f + input[i].LengthSquared() + input[j].LengthSquared());
                                penalty += stride * 48 * contrast;
                            }
                            float w = kernel[dx + 2] * kernel[dy + 2] * MathF.Exp(-penalty);
                            sum += input[j] * w;
                            weights += w;
                        }
                    }
                    // Retain fine shading rather than repeatedly blurring the same detail.
                    output[i] = Vector3.Lerp(input[i], sum / weights, MathF.Min(1, 4f / (stride * stride)));
                }
            });
            (input, output) = (output, input);
        }
        return input;
    }

    /// <summary>
    /// Denoises a path film with a linear-RGB bilateral filter.
    /// </summary>
    /// <param name="film">The accumulated path-traced image to filter.</param>
    /// <param name="radius">Neighborhood radius in pixels, from zero (copy only) through eight.</param>
    /// <param name="spatialSigma">Standard deviation of the spatial Gaussian, in pixels.</param>
    /// <param name="relativeColorSigma">
    /// Range-filter standard deviation relative to the local mean luminance. Smaller values preserve stronger edges.
    /// </param>
    /// <returns>A new row-major array of filtered linear-RGB pixels; the film is not modified.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="film"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A filter parameter is outside its supported range.</exception>
    public static Vector3[] Denoise(
        PathFilm film,
        int radius = 2,
        float spatialSigma = 1.5f,
        float relativeColorSigma = 0.25f)
    {
        ArgumentNullException.ThrowIfNull(film);
        if ((uint)radius > 8u)
        {
            throw new ArgumentOutOfRangeException(nameof(radius), "Radius must be between zero and eight pixels.");
        }

        if (!float.IsFinite(spatialSigma) || spatialSigma <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(spatialSigma), "Spatial sigma must be finite and positive.");
        }

        if (!float.IsFinite(relativeColorSigma) || relativeColorSigma <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(relativeColorSigma), "Relative color sigma must be finite and positive.");
        }

        ReadOnlySpan<Vector3> source = film.Pixels;
        var result = new Vector3[source.Length];
        if (radius == 0)
        {
            source.CopyTo(result);
            return result;
        }

        var sampled = new bool[source.Length];
        for (int i = 0; i < sampled.Length; i++)
        {
            sampled[i] = film.SampleCount(i) != 0;
        }

        var spatialWeights = new double[(radius * 2) + 1];
        double spatialDenominator = 2d * spatialSigma * spatialSigma;
        for (int offset = -radius; offset <= radius; offset++)
        {
            spatialWeights[offset + radius] = Math.Exp(-(offset * (double)offset) / spatialDenominator);
        }

        for (int y = 0; y < film.Height; y++)
        {
            int top = Math.Max(0, y - radius);
            int bottom = Math.Min(film.Height - 1, y + radius);
            for (int x = 0; x < film.Width; x++)
            {
                int index = (y * film.Width) + x;
                Vector3 center = source[index];
                if (!sampled[index])
                {
                    result[index] = center;
                    continue;
                }

                int left = Math.Max(0, x - radius);
                int right = Math.Min(film.Width - 1, x + radius);
                double localLuminance = 0d;
                double localWeight = 0d;
                for (int sampleY = top; sampleY <= bottom; sampleY++)
                {
                    int row = sampleY * film.Width;
                    double verticalWeight = spatialWeights[sampleY - y + radius];
                    for (int sampleX = left; sampleX <= right; sampleX++)
                    {
                        int neighborIndex = row + sampleX;
                        if (!sampled[neighborIndex])
                        {
                            continue;
                        }

                        double weight = verticalWeight * spatialWeights[sampleX - x + radius];
                        localLuminance += Luminance(source[neighborIndex]) * weight;
                        localWeight += weight;
                    }
                }

                double centerLuminance = Luminance(center);
                double scale = Math.Max(centerLuminance, localLuminance / localWeight);
                double colorSigma = Math.Max(scale * relativeColorSigma, 1e-6d);
                double inverseColorVariance = 1d / (2d * colorSigma * colorSigma);
                double red = 0d;
                double green = 0d;
                double blue = 0d;
                double totalWeight = 0d;
                for (int sampleY = top; sampleY <= bottom; sampleY++)
                {
                    int row = sampleY * film.Width;
                    double verticalWeight = spatialWeights[sampleY - y + radius];
                    for (int sampleX = left; sampleX <= right; sampleX++)
                    {
                        int neighborIndex = row + sampleX;
                        if (film.SampleCount(neighborIndex) == 0)
                        {
                            continue;
                        }

                        Vector3 neighbor = source[neighborIndex];
                        double deltaRed = (double)neighbor.X - center.X;
                        double deltaGreen = (double)neighbor.Y - center.Y;
                        double deltaBlue = (double)neighbor.Z - center.Z;
                        double distanceSquared =
                            (deltaRed * deltaRed) + (deltaGreen * deltaGreen) + (deltaBlue * deltaBlue);
                        double rangeWeight = distanceSquared == 0d
                            ? 1d
                            : Math.Exp(-distanceSquared * inverseColorVariance);
                        double weight = verticalWeight * spatialWeights[sampleX - x + radius] * rangeWeight;
                        red += neighbor.X * weight;
                        green += neighbor.Y * weight;
                        blue += neighbor.Z * weight;
                        totalWeight += weight;
                    }
                }

                result[index] = totalWeight > 0d
                    ? new Vector3((float)(red / totalWeight), (float)(green / totalWeight), (float)(blue / totalWeight))
                    : center;
            }
        }

        return result;
    }

    private static double Luminance(Vector3 color) =>
        (0.2126d * color.X) + (0.7152d * color.Y) + (0.0722d * color.Z);
}
