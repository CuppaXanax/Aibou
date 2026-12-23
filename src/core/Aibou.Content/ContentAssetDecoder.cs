using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Content.Materials;
using Aibou.Content.Serialization;
using StbImageSharp;

namespace Aibou.Content;

internal static class ContentAssetDecoder
{
    private static ReadOnlySpan<byte> Ktx2Identifier =>
        [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];

    internal static Task<AibouModelPackage> ImportModelAsync(
        IAssetImporter? importer,
        string uri,
        Stream stream,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Path.GetExtension(uri).Equals(".aiboubin", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(AibouBinaryCodec.ReadModelPackage(stream));
        }

        if (importer is null)
        {
            throw new NotSupportedException($"No model importer is registered for '{uri}'.");
        }

        return importer.ImportModelAsync(uri, stream, cancellationToken);
    }

    internal static async Task<MaterialAssetDto?> ReadMaterialAsync(Stream stream, CancellationToken cancellationToken) =>
        await JsonSerializer.DeserializeAsync(stream, MaterialJsonContext.Default.MaterialAssetDto, cancellationToken).ConfigureAwait(false);

    internal static MaterialAssetDto? ReadMaterial(ReadOnlyMemory<byte> data) =>
        JsonSerializer.Deserialize(data.Span, MaterialJsonContext.Default.MaterialAssetDto);

    internal static AibouMaterial ValidateMaterial(
        MaterialAssetDto dto,
        string name,
        IReadOnlySet<string> customMaterialTemplates)
    {
        MaterialAssetValidator.Validate(dto, customMaterialTemplates, allowUnresolvedTemplateIds: true);
        return MaterialAssetValidator.ToMaterial(dto, name);
    }

    internal static AibouTexture DecodeTexture(Stream stream, string name)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return DecodeTexture(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), name);
    }

    internal static AibouTexture DecodeTexture(ReadOnlyMemory<byte> data, string name)
    {
        if (data.Span.StartsWith(Ktx2Identifier))
        {
            return Ktx2TextureReader.Read(data.Span, name);
        }

        using MemoryStream stream = CreateReadOnlyMemoryStream(data);
        ImageResult image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        return new AibouTexture
        {
            Name = name,
            Width = (uint)image.Width,
            Height = (uint)image.Height,
            RgbaPixels = image.Data
        };
    }

    internal static ImageResult DecodeImageFromBytes(ReadOnlyMemory<byte> data)
    {
        using MemoryStream stream = CreateReadOnlyMemoryStream(data);
        return ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
    }

    internal static MemoryStream CreateReadOnlyMemoryStream(ReadOnlyMemory<byte> data)
    {
        if (System.Runtime.InteropServices.MemoryMarshal.TryGetArray(data, out ArraySegment<byte> segment) && segment.Array is not null)
        {
            return new MemoryStream(segment.Array, segment.Offset, segment.Count, writable: false);
        }

        return new MemoryStream(data.ToArray(), writable: false);
    }
}
