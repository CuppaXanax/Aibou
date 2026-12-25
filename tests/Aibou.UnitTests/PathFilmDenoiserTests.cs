using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PathFilmDenoiserTests
{
    [Theory]
    [InlineData("normal")]
    [InlineData("depth")]
    [InlineData("albedo")]
    public void GuidedPassesReduceNoiseWithoutCrossingSurfaceEdges(string guide)
    {
        const int width = 37;
        const int height = 9;
        var layers = new PathLayers[width * height];
        var expected = new Vector3[layers.Length];
        var rng = new Random(12);
        for (int i = 0; i < layers.Length; i++)
        {
            bool right = i % width >= 18;
            expected[i] = new Vector3(right ? 2 : .5f);
            layers[i] = new PathLayers
            {
                Beauty = expected[i] + new Vector3(.3f * (rng.NextSingle() - .5f)),
                Normal = right && guide == "normal" ? Vector3.UnitX : Vector3.UnitZ,
                Depth = right && guide == "depth" ? 4 : 1,
                Albedo = right && guide == "albedo" ? Vector3.One : Vector3.Zero
            };
        }
        var original = layers.ToArray();
        var first = PathFilmDenoiser.DenoiseLayers(layers, width, height, 1);
        var result = PathFilmDenoiser.DenoiseLayers(layers, width, height);
        Assert.True(RootMeanSquareError(result, expected) < RootMeanSquareError(first, expected));
        Assert.InRange(result[17].X, .4f, .6f);
        Assert.InRange(result[18].X, 1.9f, 2.1f);
        Assert.Equal(original, layers);
    }

    [Fact]
    public void Denoise_PreservesStepSignalAndDoesNotModifyFilm()
    {
        var film = new PathFilm(12, 5, 1);
        for (int y = 0; y < film.Height; y++)
        {
            for (int x = 0; x < film.Width; x++)
            {
                Vector3 signal = x < film.Width / 2
                    ? new Vector3(0.2f, 0.1f, 0.05f)
                    : new Vector3(1.5f, 0.75f, 0.3f);
                film.AddSample((y * film.Width) + x, signal);
            }
        }

        Vector3[] before = film.Pixels.ToArray();
        Vector3[] filtered = PathFilmDenoiser.Denoise(film);

        Assert.NotSame(before, filtered);
        Assert.Equal(before, film.Pixels.ToArray());
        Assert.Equal(before[2], filtered[2]);
        Assert.Equal(before[9], filtered[9]);
        Assert.True(filtered[5].X < 0.3f, $"Dark-side edge shifted to {filtered[5]}.");
        Assert.True(filtered[6].X > 1.4f, $"Bright-side edge shifted to {filtered[6]}.");
    }

    [Fact]
    public void Denoise_ReducesErrorOnNoisyPathTracerFilmAgainstConvergedReference()
    {
        const int width = 24;
        const int height = 16;
        PathScene scene = CreateLitPlaneScene();
        CameraState cameraState = CameraState.CreateDefault(width, height);
        cameraState.Position = new Vector3(0f, 0f, 1f);
        cameraState.Target = Vector3.Zero;
        cameraState.Up = Vector3.UnitY;
        cameraState.ProjectionType = CameraProjectionType.Orthographic;
        cameraState.OrthographicHeight = 2f;
        using var tracer = new PathTracer(scene, new PathCamera(cameraState), width, height, seed: 71);
        PathFilm noisy = tracer.CreateFilm();
        PathFilm reference = tracer.CreateFilm();

        for (int sample = 0; sample < 4; sample++)
        {
            tracer.RenderSample(noisy, maximum: 4);
        }

        for (int sample = 0; sample < 1024; sample++)
        {
            tracer.RenderSample(reference, maximum: 1024);
        }

        Vector3[] noisyPixels = noisy.Pixels.ToArray();
        Vector3[] referencePixels = reference.Pixels.ToArray();
        Vector3[] filtered = PathFilmDenoiser.Denoise(noisy);
        double noisyError = RootMeanSquareError(noisyPixels, referencePixels);
        double filteredError = RootMeanSquareError(filtered, referencePixels);
        double referenceMean = referencePixels.Average(Luminance);
        double filteredMean = filtered.Average(Luminance);

        Assert.True(referenceMean > 0d, "The path-traced reference did not receive light.");
        Assert.True(noisyError > 0d, "The low-sample path film unexpectedly contains no transport noise.");
        Assert.True(filteredError < noisyError * 0.9d,
            $"Denoised RMSE {filteredError:F5} did not improve on noisy RMSE {noisyError:F5}.");
        Assert.InRange(Math.Abs(filteredMean - referenceMean) / referenceMean, 0d, 0.08d);
        Assert.Equal(4, noisy.SampleCount(0));
        Assert.Equal(1024, reference.SampleCount(0));
    }

    [Fact]
    public void Denoise_ValidatesParametersAndLeavesUnsampledPixelsAlone()
    {
        var film = new PathFilm(2, 1, 3);
        film.AddSample(0, new Vector3(1f, 0.5f, 0.25f));
        Vector3[] filtered = PathFilmDenoiser.Denoise(film);

        Assert.Equal(film.Pixels[0], filtered[0]);
        Assert.Equal(Vector3.Zero, filtered[1]);
        Assert.Throws<ArgumentNullException>(() => PathFilmDenoiser.Denoise(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => PathFilmDenoiser.Denoise(film, radius: 9));
        Assert.Throws<ArgumentOutOfRangeException>(() => PathFilmDenoiser.Denoise(film, spatialSigma: float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => PathFilmDenoiser.Denoise(film, relativeColorSigma: 0f));
    }

    private static PathScene CreateLitPlaneScene()
    {
        const uint diffuseId = 1;
        const uint emitterId = 2;
        RayTriangle[] triangles =
        [
            CreateTriangle(1, diffuseId,
                new Vector3(-20f, -20f, 0f), new Vector3(20f, -20f, 0f), new Vector3(20f, 20f, 0f), 0),
            CreateTriangle(1, diffuseId,
                new Vector3(-20f, -20f, 0f), new Vector3(20f, 20f, 0f), new Vector3(-20f, 20f, 0f), 1),
            CreateTriangle(2, emitterId,
                new Vector3(-1f, 0.7f, 2f), new Vector3(1f, 0.7f, 2f), new Vector3(1f, -0.7f, 2f), 0),
            CreateTriangle(2, emitterId,
                new Vector3(-1f, 0.7f, 2f), new Vector3(1f, -0.7f, 2f), new Vector3(-1f, -0.7f, 2f), 1)
        ];
        PathMaterial[] materials =
        [
            new PathMaterial(diffuseId, new Vector3(0.72f, 0.46f, 0.28f), Roughness: 0.82f),
            new PathMaterial(emitterId, Vector3.Zero, Emission: new Vector3(8f, 6f, 4f))
        ];
        return new PathScene(triangles, materials, Vector3.Zero);
    }

    private static RayTriangle CreateTriangle(
        uint instanceId,
        uint materialId,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        uint primitiveIndex)
    {
        RayVertex Vertex(Vector3 position) =>
            new(position, Vector3.UnitZ, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero, Vector4.One);
        return new RayTriangle(
            instanceId,
            primitiveIndex,
            Vertex(a),
            Vertex(b),
            Vertex(c),
            new RaySurface(materialId, TwoSided: true));
    }

    private static double RootMeanSquareError(ReadOnlySpan<Vector3> actual, ReadOnlySpan<Vector3> expected)
    {
        double squaredError = 0d;
        for (int i = 0; i < actual.Length; i++)
        {
            double red = actual[i].X - expected[i].X;
            double green = actual[i].Y - expected[i].Y;
            double blue = actual[i].Z - expected[i].Z;
            squaredError += (red * red) + (green * green) + (blue * blue);
        }

        return Math.Sqrt(squaredError / (actual.Length * 3));
    }

    private static double Luminance(Vector3 color) =>
        (0.2126d * color.X) + (0.7152d * color.Y) + (0.0722d * color.Z);
}
