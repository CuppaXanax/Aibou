using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Aibou.Rendering.Reference;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PathFilmTests
{
    [Fact]
    public void AddSample_UpdatesLinearMeanAndAdaptiveError()
    {
        var film = new PathFilm(2, 1, 7);
        Assert.Equal(0, film.SampleCount(0));
        Assert.True(film.NeedsSample(0, minimum: 2, maximum: 10, relativeError: 0.1f, absoluteError: 0f));

        film.AddSample(0, new Vector3(2f, 4f, 6f));
        film.AddSample(0, new Vector3(4f, 8f, 10f));

        Assert.Equal(2, film.SampleCount(0));
        Assert.Equal(new Vector3(3f, 6f, 8f), film.Pixels[0]);
        Assert.True(film.NeedsSample(0, minimum: 2, maximum: 10, relativeError: 0.01f, absoluteError: 0f));
        Assert.False(film.NeedsSample(0, minimum: 2, maximum: 2, relativeError: 0f, absoluteError: 0f));

        film.AddSample(1, new Vector3(5f));
        film.AddSample(1, new Vector3(5f));
        Assert.False(film.NeedsSample(1, minimum: 2, maximum: 10, relativeError: 0f, absoluteError: 0f));
    }

    [Fact]
    public void SaveLoad_IsDeterministicAndPreservesResumeStatistics()
    {
        var original = new PathFilm(2, 1, 0xAABBCCDD);
        original.AddSample(0, new Vector3(1f, 20f, 3f));
        original.AddSample(0, new Vector3(9f, 4f, 11f));
        original.AddSample(1, new Vector3(1000f, 2f, 0f));

        byte[] checkpoint;
        using (var stream = new MemoryStream())
        {
            original.Save(stream);
            checkpoint = stream.ToArray();
        }

        using (var sameCheckpoint = new MemoryStream())
        {
            original.Save(sameCheckpoint);
            Assert.Equal(checkpoint, sameCheckpoint.ToArray());
        }

        using var input = new MemoryStream(checkpoint, writable: false);
        PathFilm resumed = PathFilm.Load(input, 0xAABBCCDD);
        Assert.Equal(original.Width, resumed.Width);
        Assert.Equal(original.Height, resumed.Height);
        Assert.Equal(original.Fingerprint, resumed.Fingerprint);
        Assert.Equal(original.Pixels.ToArray(), resumed.Pixels.ToArray());
        Assert.Equal(original.SampleCount(0), resumed.SampleCount(0));
        Assert.Equal(
            original.NeedsSample(0, 1, 20, 0.01f, 0.001f),
            resumed.NeedsSample(0, 1, 20, 0.01f, 0.001f));

        original.AddSample(0, new Vector3(3f, 1f, 8f));
        resumed.AddSample(0, new Vector3(3f, 1f, 8f));
        Assert.Equal(original.Pixels.ToArray(), resumed.Pixels.ToArray());
        Assert.Equal(
            original.NeedsSample(0, 1, 20, 0.01f, 0.001f),
            resumed.NeedsSample(0, 1, 20, 0.01f, 0.001f));
    }

    [Fact]
    public void SaveLoad_PreservesAovsAndReadsVersionOneCheckpoints()
    {
        const ulong fingerprint = 0x1020304050607080;
        var film = new PathFilm(1, 1, fingerprint);
        var layers = new PathLayers
        {
            Albedo = new Vector3(0.2f, 0.4f, 0.6f),
            Normal = Vector3.UnitY,
            Direct = new Vector3(1f, 2f, 3f),
            Indirect = new Vector3(4f, 5f, 6f),
            Depth = 7f
        };
        film.AddSample(0, new Vector3(5f, 7f, 9f), layers);
        PathFilm resumed = Load(Save(film), fingerprint);
        Assert.Equal(layers.Albedo, resumed.Albedo[0]);
        Assert.Equal(layers.Normal, resumed.WorldNormal[0]);
        Assert.Equal(layers.Direct, resumed.Direct[0]);
        Assert.Equal(layers.Indirect, resumed.Indirect[0]);
        Assert.Equal(layers.Depth, resumed.Depth[0]);

        PathFilm legacy = Load(CreateVersionOneFilm(fingerprint), fingerprint);
        Assert.Equal(new Vector3(1f, 2f, 3f), legacy.Pixels[0]);
        Assert.Equal(Vector3.Zero, legacy.Albedo[0]);
        Assert.Equal(Vector3.Zero, legacy.Direct[0]);
    }

    [Fact]
    public void CheckpointLoad_RejectsCorruptOrIncompatibleData()
    {
        byte[] valid = Save(new PathFilm(1, 1, 55));

        Assert.Throws<InvalidDataException>(() => Load(valid, 56));

        byte[] corrupt = (byte[])valid.Clone();
        corrupt[30] ^= 0x80;
        Assert.Throws<InvalidDataException>(() => Load(corrupt, 55));

        byte[] unsupportedVersion = (byte[])valid.Clone();
        BitConverter.GetBytes(99).CopyTo(unsupportedVersion, 8);
        Assert.Throws<InvalidDataException>(() => Load(unsupportedVersion, 55));

        byte[] invalidDimensions = (byte[])valid.Clone();
        BitConverter.GetBytes(int.MaxValue).CopyTo(invalidDimensions, 12);
        Assert.Throws<InvalidDataException>(() => Load(invalidDimensions, 55));

        Assert.Throws<InvalidDataException>(() => Load(valid[..^1], 55));
        Assert.Throws<InvalidDataException>(() => Load([.. valid, 0], 55));
        Assert.Throws<InvalidDataException>(() => Load([], 55));
    }

    [Fact]
    public void ConstructorAndSampling_RejectInvalidInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PathFilm(0, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PathFilm(1, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PathFilm.ValidateDimensions(3841, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PathFilm.ValidateDimensions(2161, 3840));

        var film = new PathFilm(1, 1, 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => film.SampleCount(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => film.AddSample(1, Vector3.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => film.AddSample(0, new Vector3(float.NaN)));
        Assert.Throws<ArgumentOutOfRangeException>(() => film.AddSample(0, new Vector3(float.PositiveInfinity)));
        Assert.Throws<ArgumentOutOfRangeException>(() => film.AddSample(0, new Vector3(-1f, 0f, 0f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => film.NeedsSample(0, 0, 1, 0f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => film.NeedsSample(0, 1, 0, 0f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => film.NeedsSample(0, 1, 1, float.NaN, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => film.NeedsSample(0, 1, 1, 0f, -1f));
    }

    [Fact]
    public void ValidateDimensions_SupportsUhdInEitherOrientation()
    {
        Assert.Equal(3840 * 2160, PathFilm.ValidateDimensions(3840, 2160));
        Assert.Equal(3840 * 2160, PathFilm.ValidateDimensions(2160, 3840));
        Assert.Equal(1920 * 1080, PathFilm.ValidateDimensions(1080, 1920));
    }

    [Fact]
    public void Load_RejectsSeekablePayloadLengthBeforeAllocatingFilm()
    {
        byte[] truncatedUhd = Save(new PathFilm(1, 1, 55));
        BitConverter.GetBytes(3840).CopyTo(truncatedUhd, 12);
        BitConverter.GetBytes(2160).CopyTo(truncatedUhd, 16);

        Assert.Throws<InvalidDataException>(() => Load(truncatedUhd, 55));
    }

    [Fact]
    public void SamplingHotPath_DoesNotAllocate()
    {
        var film = new PathFilm(1, 1, 0);
        for (int i = 0; i < 32; i++)
        {
            film.AddSample(0, Vector3.One);
            _ = film.NeedsSample(0, 1, 100, 0.01f, 0.01f);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            film.AddSample(0, Vector3.One);
            _ = film.SampleCount(0);
            _ = film.Pixels[0];
            _ = film.NeedsSample(0, 1, 2000, 0.01f, 0.01f);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static byte[] Save(PathFilm film)
    {
        using var stream = new MemoryStream();
        film.Save(stream);
        return stream.ToArray();
    }

    private static PathFilm Load(byte[] bytes, ulong fingerprint)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return PathFilm.Load(stream, fingerprint);
    }

    private static byte[] CreateVersionOneFilm(ulong fingerprint)
    {
        byte[] header = new byte[28];
        "AIBFILM1"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), 1);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), 1);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(20), fingerprint);
        byte[] record = new byte[36];
        BinaryPrimitives.WriteInt32LittleEndian(record, 1);
        BinaryPrimitives.WriteInt64LittleEndian(record.AsSpan(4), BitConverter.DoubleToInt64Bits(1d));
        BinaryPrimitives.WriteInt64LittleEndian(record.AsSpan(12), BitConverter.DoubleToInt64Bits(2d));
        BinaryPrimitives.WriteInt64LittleEndian(record.AsSpan(20), BitConverter.DoubleToInt64Bits(3d));
        byte[] digest = SHA256.HashData([.. header, .. record]);
        return [.. header, .. record, .. digest];
    }
}
