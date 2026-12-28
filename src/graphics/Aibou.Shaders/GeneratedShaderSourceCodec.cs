using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.Shaders;

/// <summary>Decodes a generated shader source stored as a compressed UTF-8 blob.</summary>
public static class GeneratedShaderSourceCodec
{
    /// <summary>Decodes a Deflate-compressed UTF-8 shader source and validates its declared length.</summary>
    /// <param name="compressedUtf8">The Deflate-compressed UTF-8 source bytes.</param>
    /// <param name="uncompressedLength">The expected length of the uncompressed UTF-8 source.</param>
    /// <returns>The decoded shader source.</returns>
    public static string Decode(ReadOnlySpan<byte> compressedUtf8, int uncompressedLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(uncompressedLength);

        byte[] compressedBytes = compressedUtf8.ToArray();
        byte[] uncompressedBytes = new byte[uncompressedLength];
        using var input = new MemoryStream(compressedBytes, writable: false);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);

        int totalRead = 0;
        while (totalRead < uncompressedBytes.Length)
        {
            int bytesRead = deflate.Read(uncompressedBytes, totalRead, uncompressedBytes.Length - totalRead);
            if (bytesRead == 0)
            {
                throw new InvalidDataException("The compressed shader source is shorter than its declared length.");
            }

            totalRead += bytesRead;
        }

        if (deflate.ReadByte() != -1)
        {
            throw new InvalidDataException("The compressed shader source is longer than its declared length.");
        }

        return Encoding.UTF8.GetString(uncompressedBytes);
    }

    /// <summary>Computes the stable fingerprint used for generated shader artifacts.</summary>
    /// <param name="language">The numeric shader language identifier.</param>
    /// <param name="profile">The target profile, if any.</param>
    /// <param name="source">The complete shader source.</param>
    /// <param name="entryIds">The shader entry identifiers included in the artifact.</param>
    /// <returns>The stable SHA-256 fingerprint.</returns>
    public static string ComputeFingerprint(int language, string? profile, string source, IReadOnlyList<string> entryIds)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(entryIds);

        string input = "AibouShaderArtifact/v1\0" +
            language.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\0" +
            (profile ?? string.Empty) + "\0" +
            string.Join("\0", entryIds.OrderBy(static id => id, StringComparer.Ordinal)) + "\0" +
            source;
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        var fingerprint = new StringBuilder("sha256:");
        foreach (byte value in hash)
        {
            fingerprint.Append(value.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        }

        return fingerprint.ToString();
    }
}
