using System.Numerics;
using Aibou.Cinematics.Movie;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Reference;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PathFilmExportTests
{
    [Fact]
    public void WriteExrHalf_RoundTripsLinearPixelsIncludingHdrValues()
    {
        var film = new PathFilm(width: 2, height: 1, fingerprint: 42);
        film.AddSample(0, new Vector3(0.25f, 0.5f, 0.75f));
        film.AddSample(1, new Vector3(2f, 8f, 32f));

        using var stream = new MemoryStream();
        LinearImageExport.WriteExrHalf(stream, film.Pixels, film.Width, film.Height);

        HdrEnvironment decoded = HdrEnvironmentCodec.Import(stream.ToArray());
        Assert.Equal(2, decoded.Width);
        Assert.Equal(1, decoded.Height);
        Assert.Equal(new Vector3(0.25f, 0.5f, 0.75f), decoded.Pixels.Span[0]);
        Assert.Equal(new Vector3(2f, 8f, 32f), decoded.Pixels.Span[1]);
    }

    [Fact]
    public void WriteExrHalf_RejectsInsufficientPixels()
    {
        using var stream = new MemoryStream();

        Assert.Throws<ArgumentException>(() =>
            LinearImageExport.WriteExrHalf(stream, [Vector3.One], width: 2, height: 1));
    }
}
