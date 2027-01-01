using System.Buffers.Binary;
using System.Runtime.InteropServices;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using StbImageSharp;
using Aibou.Content;
using Aibou.Content.Cooking;

namespace Aibou.Cooker;

internal enum TextureColorSpace : byte
{
    Srgb,
    Linear,
    Normal,
    SingleChannel
}

internal sealed class TextureCooker(CookJobs? jobs = null) : IAssetCooker
{
    private const int BlockBytes = 4 * 4 * 4;
    private const int BlocksPerBatch = 64;

    private readonly CookJobs _jobs = jobs ?? CookJobs.Serial;

    private static ReadOnlySpan<byte> Ktx2Identifier =>
        [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];

    public string Name => nameof(TextureCooker);
    public string AssetType => "texture";
    public int Version => 1;

    public bool CanCook(string sourcePath) =>
        Path.GetExtension(sourcePath).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".tga" or ".bmp";

    public string GetCookedRelativePath(string sourceRelativePath) =>
        Path.ChangeExtension(sourceRelativePath, ".ktx2").Replace('\\', '/');

    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes) => [];

    public async ValueTask<AssetCookResult> CookAsync(
        AssetCookContext context,
        CancellationToken cancellationToken = default)
    {
        byte[] sourceBytes = await File.ReadAllBytesAsync(context.SourcePath, cancellationToken).ConfigureAwait(false);
        ImageResult image;
        try
        {
            image = ImageResult.FromMemory(sourceBytes, ColorComponents.RedGreenBlueAlpha);
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            throw new InvalidDataException($"Texture '{context.SourceRelativePath}' is not a supported PNG, JPEG, TGA, or BMP image.", exception);
        }

        if (image.Width <= 0 || image.Height <= 0)
        {
            throw new InvalidDataException($"Texture '{context.SourceRelativePath}' has invalid dimensions.");
        }

        TextureProfile profile = SelectProfile(context.SourceRelativePath, context.TargetPlatform);
        byte[] cookedBytes = EncodePixels(
            image.Width,
            image.Height,
            profile,
            EncodeLevels(image.Data, image.Width, image.Height, profile.Format, _jobs));
        await File.WriteAllBytesAsync(context.OutputPath, cookedBytes, cancellationToken).ConfigureAwait(false);
        return new AssetCookResult(
            context.SourceRelativePath,
            context.OutputRelativePath,
            sourceBytes.LongLength,
            cookedBytes.LongLength,
            false,
            Name,
            AlignmentBytes: 16);
    }

    /// <summary>Gets the block format a texture is stored in. Colour spaces that share a format share their encoded levels.</summary>
    internal static CompressionFormat GetFormat(string sourcePath, string target, TextureColorSpace colorSpace) =>
        SelectProfile(sourcePath, target, colorSpace).Format;

    /// <summary>Wraps levels from <see cref="EncodeLevels"/> in a KTX2 container.</summary>
    internal static byte[] EncodePixels(
        int width,
        int height,
        string sourcePath,
        string target,
        TextureColorSpace colorSpace,
        byte[][] levels) =>
        EncodePixels(width, height, SelectProfile(sourcePath, target, colorSpace), levels);

    private static byte[] EncodePixels(int width, int height, TextureProfile profile, byte[][] levels)
    {
        int expectedMipCount = Ktx2MipLayout.GetFullMipLevelCount((uint)width, (uint)height);
        if (levels.Length < expectedMipCount)
        {
            throw new InvalidDataException(
                $"Texture encoder returned {levels.Length} mip levels; {expectedMipCount} are required for {width}x{height}.");
        }

        if (levels.Length > expectedMipCount)
        {
            Array.Resize(ref levels, expectedMipCount);
        }

        return WriteKtx2(width, height, profile, levels);
    }

    /// <summary>
    /// Builds and encodes the mip chain. Blocks are encoded independently, so each distinct block is encoded once and
    /// batches of them run on every free job, with the same bytes as encoding the whole image in one go.
    /// </summary>
    internal static byte[][] EncodeLevels(byte[] rgbaPixels, int width, int height, CompressionFormat format, CookJobs jobs)
    {
        if (format == CompressionFormat.Rgba)
        {
            return BuildRgbaMipChain(rgbaPixels, width, height);
        }

        // The encoder's own mip chain, which filters differently from BuildRgbaMipChain.
        var mipEncoder = new BcEncoder(CompressionFormat.Rgba);
        mipEncoder.Options.IsParallel = false;
        mipEncoder.OutputOptions.GenerateMipMaps = true;
        byte[][] mips = mipEncoder.EncodeToRawBytes(rgbaPixels, width, height, PixelFormat.Rgba32);

        var blockIndices = new int[mips.Length][];
        var distinct = new Dictionary<BlockPixels, int>();
        int mipWidth = width;
        int mipHeight = height;
        for (int level = 0; level < mips.Length; level++)
        {
            blockIndices[level] = IndexBlocks(mips[level], mipWidth, mipHeight, distinct);
            mipWidth = Math.Max(1, mipWidth / 2);
            mipHeight = Math.Max(1, mipHeight / 2);
        }

        var blocks = new BlockPixels[distinct.Count];
        foreach ((BlockPixels block, int index) in distinct)
        {
            blocks[index] = block;
        }

        int encodedBlockBytes = format == CompressionFormat.Bc4 ? 8 : 16;
        var encoded = new byte[checked(blocks.Length * encodedBlockBytes)];
        jobs.For((blocks.Length + BlocksPerBatch - 1) / BlocksPerBatch, batch =>
        {
            int start = batch * BlocksPerBatch;
            ReadOnlySpan<BlockPixels> source = blocks.AsSpan(start, Math.Min(BlocksPerBatch, blocks.Length - start));
            EncodeBlocks(source, format).CopyTo(encoded.AsSpan(start * encodedBlockBytes));
        });

        var levels = new byte[mips.Length][];
        for (int level = 0; level < levels.Length; level++)
        {
            int[] indices = blockIndices[level];
            byte[] output = levels[level] = new byte[indices.Length * encodedBlockBytes];
            for (int i = 0; i < indices.Length; i++)
            {
                encoded.AsSpan(indices[i] * encodedBlockBytes, encodedBlockBytes).CopyTo(output.AsSpan(i * encodedBlockBytes));
            }
        }

        return levels;
    }

    private static int[] IndexBlocks(byte[] pixels, int width, int height, Dictionary<BlockPixels, int> distinct)
    {
        int columns = (width + 3) / 4;
        int rows = (height + 3) / 4;
        var indices = new int[checked(columns * rows)];
        ReadOnlySpan<uint> source = MemoryMarshal.Cast<byte, uint>(pixels);
        Span<uint> block = stackalloc uint[16];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                for (int y = 0; y < 4; y++)
                {
                    int sourceRow = Math.Min(row * 4 + y, height - 1) * width;
                    for (int x = 0; x < 4; x++)
                    {
                        block[y * 4 + x] = source[sourceRow + Math.Min(column * 4 + x, width - 1)];
                    }
                }

                BlockPixels key = MemoryMarshal.Cast<uint, BlockPixels>(block)[0];
                ref int index = ref CollectionsMarshal.GetValueRefOrAddDefault(distinct, key, out bool exists);
                if (!exists)
                {
                    index = distinct.Count - 1;
                }

                indices[row * columns + column] = index;
            }
        }

        return indices;
    }

    // Lays the blocks side by side as an image four pixels tall.
    private static byte[] EncodeBlocks(ReadOnlySpan<BlockPixels> blocks, CompressionFormat format)
    {
        int stride = blocks.Length * 16;
        var strip = new byte[blocks.Length * BlockBytes];
        ReadOnlySpan<byte> source = MemoryMarshal.AsBytes(blocks);
        for (int i = 0; i < blocks.Length; i++)
        {
            for (int y = 0; y < 4; y++)
            {
                source.Slice(i * BlockBytes + y * 16, 16).CopyTo(strip.AsSpan(y * stride + i * 16));
            }
        }

        var encoder = new BcEncoder(format);
        encoder.Options.IsParallel = false;
        encoder.Options.TaskCount = 1;
        encoder.OutputOptions.GenerateMipMaps = false;
        encoder.OutputOptions.Quality = CompressionQuality.BestQuality;
        encoder.InputOptions.Bc4Component = ColorComponent.R;
        encoder.InputOptions.Bc5Component1 = ColorComponent.R;
        encoder.InputOptions.Bc5Component2 = ColorComponent.G;
        return encoder.EncodeToRawBytes(strip, blocks.Length * 4, 4, PixelFormat.Rgba32)[0];
    }

    private static TextureProfile SelectProfile(
        string path,
        string target,
        TextureColorSpace? explicitColorSpace = null)
    {
        TextureColorSpace colorSpace = explicitColorSpace ?? GetFilenameColorSpace(path);
        if (target.Equals("web", StringComparison.OrdinalIgnoreCase))
        {
            bool srgb = colorSpace == TextureColorSpace.Srgb;
            uint vkFormat = srgb ? 43u : 37u;
            return new TextureProfile(CompressionFormat.Rgba, vkFormat, ColorModel: 1, BytesPerBlock: 4, Srgb: srgb);
        }

        if (colorSpace == TextureColorSpace.Normal)
        {
            return new TextureProfile(CompressionFormat.Bc5, 141, ColorModel: 132, BytesPerBlock: 16, Srgb: false);
        }

        if (colorSpace == TextureColorSpace.SingleChannel)
        {
            return new TextureProfile(CompressionFormat.Bc4, 139, ColorModel: 131, BytesPerBlock: 8, Srgb: false);
        }

        bool isSrgb = colorSpace == TextureColorSpace.Srgb;
        return new TextureProfile(
            CompressionFormat.Bc7,
            isSrgb ? 146u : 145u,
            ColorModel: 134,
            BytesPerBlock: 16,
            Srgb: isSrgb);
    }

    private static TextureColorSpace GetFilenameColorSpace(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        if (stem.EndsWith("_normal", StringComparison.OrdinalIgnoreCase) ||
            stem.EndsWith("_normalmap", StringComparison.OrdinalIgnoreCase) ||
            stem.EndsWith("_nrm", StringComparison.OrdinalIgnoreCase))
        {
            return TextureColorSpace.Normal;
        }

        if (stem.EndsWith("_mask", StringComparison.OrdinalIgnoreCase) ||
            stem.EndsWith("_roughness", StringComparison.OrdinalIgnoreCase) ||
            stem.EndsWith("_metallic", StringComparison.OrdinalIgnoreCase) ||
            stem.EndsWith("_ao", StringComparison.OrdinalIgnoreCase) ||
            stem.EndsWith("_occlusion", StringComparison.OrdinalIgnoreCase))
        {
            return TextureColorSpace.SingleChannel;
        }

        return TextureColorSpace.Srgb;
    }

    private static byte[][] BuildRgbaMipChain(byte[] source, int width, int height)
    {
        var levels = new List<byte[]>();
        byte[] previous = source;
        int previousWidth = width;
        int previousHeight = height;
        levels.Add(previous);
        while (previousWidth > 1 || previousHeight > 1)
        {
            int nextWidth = Math.Max(1, previousWidth / 2);
            int nextHeight = Math.Max(1, previousHeight / 2);
            var next = new byte[checked(nextWidth * nextHeight * 4)];
            for (int y = 0; y < nextHeight; y++)
            {
                for (int x = 0; x < nextWidth; x++)
                {
                    for (int channel = 0; channel < 4; channel++)
                    {
                        int sum = 0;
                        int sampleCount = 0;
                        for (int dy = 0; dy < 2; dy++)
                        {
                            int sourceY = y * 2 + dy;
                            if (sourceY >= previousHeight)
                            {
                                continue;
                            }

                            for (int dx = 0; dx < 2; dx++)
                            {
                                int sourceX = x * 2 + dx;
                                if (sourceX < previousWidth)
                                {
                                    sum += previous[(sourceY * previousWidth + sourceX) * 4 + channel];
                                    sampleCount++;
                                }
                            }
                        }

                        next[(y * nextWidth + x) * 4 + channel] = (byte)((sum + sampleCount / 2) / sampleCount);
                    }
                }
            }

            levels.Add(next);
            previous = next;
            previousWidth = nextWidth;
            previousHeight = nextHeight;
        }

        return levels.ToArray();
    }

    private static byte[] WriteKtx2(int width, int height, TextureProfile profile, byte[][] levels)
    {
        if (levels.Length != Ktx2MipLayout.GetFullMipLevelCount((uint)width, (uint)height))
        {
            throw new InvalidDataException("KTX2 mip chain does not match the dimensions' full mip count.");
        }

        const int headerLength = 80;
        const int levelIndexLength = 24;
        int dfdOffset = checked(headerLength + levels.Length * levelIndexLength);
        byte[] dfd = CreateDfd(profile);
        int dataOffset = Align8(checked(dfdOffset + dfd.Length));
        long totalLength = dataOffset;
        var offsets = new long[levels.Length];
        int mipWidth = width;
        int mipHeight = height;
        for (int i = 0; i < levels.Length; i++)
        {
            totalLength = Align8(totalLength);
            offsets[i] = totalLength;
            totalLength = checked(totalLength + levels[i].LongLength);
            mipWidth = Math.Max(1, mipWidth / 2);
            mipHeight = Math.Max(1, mipHeight / 2);
        }

        if (totalLength > int.MaxValue)
        {
            throw new InvalidDataException("Texture KTX2 payload exceeds the supported 2 GiB limit.");
        }

        byte[] output = new byte[(int)totalLength];
        Ktx2Identifier.CopyTo(output);
        Span<byte> header = output.AsSpan(12, 68);
        BinaryPrimitives.WriteUInt32LittleEndian(header, profile.VkFormat);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], (uint)height);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header[24..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[28..], (uint)levels.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header[32..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header[36..], (uint)dfdOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(header[40..], (uint)dfd.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header[44..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header[48..], 0);
        BinaryPrimitives.WriteUInt64LittleEndian(header[52..], 0);
        BinaryPrimitives.WriteUInt64LittleEndian(header[60..], 0);

        int levelWidth = width;
        int levelHeight = height;
        for (int i = 0; i < levels.Length; i++)
        {
            Span<byte> entry = output.AsSpan(headerLength + i * levelIndexLength, levelIndexLength);
            BinaryPrimitives.WriteUInt64LittleEndian(entry, (ulong)offsets[i]);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], (ulong)levels[i].Length);
            ulong uncompressedLength = profile.BytesPerBlock == 4
                ? (ulong)checked(levelWidth * levelHeight * 4)
                : (ulong)(Math.Max(1, (levelWidth + 3) / 4) * Math.Max(1, (levelHeight + 3) / 4) * profile.BytesPerBlock);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], uncompressedLength);
            levels[i].CopyTo(output.AsSpan((int)offsets[i]));
            levelWidth = Math.Max(1, levelWidth / 2);
            levelHeight = Math.Max(1, levelHeight / 2);
        }

        dfd.CopyTo(output.AsSpan(dfdOffset));
        return output;
    }

    private static byte[] CreateDfd(TextureProfile profile)
    {
        int sampleCount = profile.Format switch
        {
            CompressionFormat.Rgba => 4,
            CompressionFormat.Bc5 => 2,
            _ => 1
        };
        int descriptorSize = checked(24 + (sampleCount * 16));
        byte[] dfd = new byte[4 + descriptorSize];
        BinaryPrimitives.WriteUInt32LittleEndian(dfd, (uint)dfd.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(dfd.AsSpan(4), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(dfd.AsSpan(6), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(dfd.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(dfd.AsSpan(10), checked((ushort)descriptorSize));
        dfd[12] = (byte)profile.ColorModel;
        dfd[13] = 1;
        dfd[14] = profile.Srgb ? (byte)2 : (byte)1;
        dfd[15] = 0;
        dfd[16] = profile.Format == CompressionFormat.Rgba ? (byte)0 : (byte)3;
        dfd[17] = profile.Format == CompressionFormat.Rgba ? (byte)0 : (byte)3;
        dfd[18] = 0;
        dfd[19] = 0;
        dfd[20] = (byte)profile.BytesPerBlock;
        for (int sampleIndex = 0; sampleIndex < sampleCount; sampleIndex++)
        {
            int sampleOffset = 28 + sampleIndex * 16;
            bool rgba = profile.Format == CompressionFormat.Rgba;
            int bits = rgba ? 8 : profile.Format == CompressionFormat.Bc7 ? 128 : 64;
            int bitOffset = rgba ? sampleIndex * 8 : sampleIndex * 64;
            byte channel = rgba ? sampleIndex == 3 ? (byte)15 : (byte)sampleIndex :
                profile.Format == CompressionFormat.Bc5 && sampleIndex == 1 ? (byte)1 : (byte)0;
            if (rgba && profile.Srgb && sampleIndex == 3)
            {
                channel |= 1 << 4;
            }

            BinaryPrimitives.WriteUInt16LittleEndian(dfd.AsSpan(sampleOffset), checked((ushort)bitOffset));
            dfd[sampleOffset + 2] = checked((byte)(bits - 1));
            dfd[sampleOffset + 3] = channel;
            BinaryPrimitives.WriteUInt32LittleEndian(dfd.AsSpan(sampleOffset + 8), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(
                dfd.AsSpan(sampleOffset + 12),
                rgba ? byte.MaxValue : uint.MaxValue);
        }

        return dfd;
    }

    private static int Align8(int value) => checked((value + 7) & ~7);
    private static long Align8(long value) => checked((value + 7) & ~7L);

    private readonly record struct BlockPixels(
        ulong Row0Left,
        ulong Row0Right,
        ulong Row1Left,
        ulong Row1Right,
        ulong Row2Left,
        ulong Row2Right,
        ulong Row3Left,
        ulong Row3Right);

    private readonly record struct TextureProfile(
        CompressionFormat Format,
        uint VkFormat,
        int ColorModel,
        int BytesPerBlock,
        bool Srgb);
}
