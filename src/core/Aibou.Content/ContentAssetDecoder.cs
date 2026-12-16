using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Content.Materials;
using StbImageSharp;

namespace Aibou.Content;

internal static class ContentAssetDecoder
{
    internal static Task<AibouModelPackage> ImportModelAsync(
        IAssetImporter importer,
        string uri,
        Stream stream,
        CancellationToken cancellationToken) =>
        importer.ImportModelAsync(uri, stream, cancellationToken);

    internal static async Task<MaterialAssetDto?> ReadMaterialAsync(Stream stream, CancellationToken cancellationToken) =>
        await JsonSerializer.DeserializeAsync(stream, MaterialJsonContext.Default.MaterialAssetDto, cancellationToken).ConfigureAwait(false);

    internal static MaterialAssetDto? ReadMaterial(ReadOnlyMemory<byte> data) =>
        JsonSerializer.Deserialize(data.Span, MaterialJsonContext.Default.MaterialAssetDto);

    internal static AibouMaterial ValidateMaterial(
        MaterialAssetDto dto,
        string name,
        IReadOnlySet<string> customMaterialTemplates)
    {
        MaterialAssetValidator.Validate(dto, customMaterialTemplates);
        return MaterialAssetValidator.ToMaterial(dto, name);
    }

    internal static AibouTexture DecodeTexture(Stream stream, string name)
    {
        ImageResult image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        return new AibouTexture
        {
            Name = name,
            Width = (uint)image.Width,
            Height = (uint)image.Height,
            RgbaPixels = image.Data
        };
    }

    internal static AibouTexture DecodeTexture(ReadOnlyMemory<byte> data, string name)
    {
        using MemoryStream stream = CreateReadOnlyMemoryStream(data);
        return DecodeTexture(stream, name);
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
