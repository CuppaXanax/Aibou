using Aibou.Audio;
using Aibou.Content;
using Aibou.Content.Importers;
using Aibou.Content.Materials;
using Aibou.Content.Serialization;
using Aibou.Core.Reload;
using Aibou.Levels;
using Aibou.Levels.Prefabs;
using StbImageSharp;
using System.Text.Json;

namespace Aibou.Cooker;

internal static class AssetValidation
{
    private static readonly IAssetImporter[] Importers = [new GltfAssetImporter(), new VrmAssetImporter(), new VrmaAssetImporter(), new PmxAssetImporter()];

    public static async Task ValidateAsync(string path, byte[] bytes)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".aiboubin":
                using (var cookedModel = new MemoryStream(bytes, writable: false))
                {
                    AibouBinaryCodec.ReadModelPackage(cookedModel);
                }
                return;
            case ".ktx2":
                Ktx2TextureReader.Read(bytes, path);
                return;
            case LevelCooker.CookedExtension:
                LevelLoader.Deserialize(bytes);
                return;
            case PrefabCooker.CookedExtension:
                PrefabSerializer.Deserialize(bytes);
                return;
            case ".wav":
                Wav16PcmDecoder.Decode(bytes);
                return;
            case ".ogg":
                ValidateOggHeader(bytes);
                return;
            case ".opus":
                OpusOggDecoder.Decode(bytes);
                return;
            case ".aiblm":
                ValidateBakedLightmap(bytes);
                return;
            case ".aibpv":
                ValidateBakedProbeVolume(bytes);
                return;
        }

        if (path.EndsWith(".aiboumat", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".aiboumat.json", StringComparison.OrdinalIgnoreCase))
        {
            MaterialAssetDto dto = JsonSerializer.Deserialize(bytes, MaterialJsonContext.Default.MaterialAssetDto)
                ?? throw new InvalidDataException("Material document is empty.");
            MaterialAssetValidator.Validate(dto, allowUnresolvedTemplateIds: true);
            return;
        }

        using var stream = new MemoryStream(bytes, writable: false);
        switch (AssetTypeRegistry.Default.InferAssetKind(path))
        {
            case AssetKind.Texture:
                ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
                break;
            case AssetKind.Model:
                var importer = Importers.FirstOrDefault(i => i.CanImport(path))
                    ?? throw new NotSupportedException("The runtime requires binary glTF. Export this model as .glb.");
                await importer.ImportModelAsync("pak://" + path, stream);
                break;
        }

        static void ValidateOggHeader(ReadOnlySpan<byte> data)
        {
            if (data.Length < 28 || !data.StartsWith("OggS"u8) || data[4] != 0 || data[26] == 0 || data.Length < 27 + data[26])
            {
                throw new InvalidDataException("Invalid Ogg header page.");
            }

            int pageLength = 27 + data[26];
            foreach (byte length in data.Slice(27, data[26]))
            {
                pageLength += length;
            }

            if (pageLength > data.Length)
            {
                throw new InvalidDataException("Truncated Ogg header page.");
            }
        }

        static void ValidateBakedLightmap(ReadOnlySpan<byte> data)
        {
            if (data.Length < 16 || !data.StartsWith("ABLM"u8))
            {
                throw new InvalidDataException("Invalid baked lightmap header.");
            }

            int version = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.Slice(4, 4));
            int width = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.Slice(8, 4));
            int height = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.Slice(12, 4));
            if (version != 1 || width <= 0 || height <= 0)
            {
                throw new InvalidDataException("Invalid baked lightmap version or dimensions.");
            }

            long expectedLength = 16L + ((long)width * height * 13L);
            if (data.Length != expectedLength)
            {
                throw new InvalidDataException($"Baked lightmap payload size mismatch: expected {expectedLength} bytes, got {data.Length}.");
            }
        }

        static void ValidateBakedProbeVolume(ReadOnlySpan<byte> data)
        {
            if (data.Length < 48 || !data.StartsWith("ABPV"u8))
            {
                throw new InvalidDataException("Invalid baked probe volume header.");
            }

            int version = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.Slice(4, 4));
            int dimX = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.Slice(36, 4));
            int dimY = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.Slice(40, 4));
            int dimZ = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.Slice(44, 4));
            if (version != 1 || dimX <= 0 || dimY <= 0 || dimZ <= 0)
            {
                throw new InvalidDataException("Invalid baked probe volume version or dimensions.");
            }

            long probeCount = (long)dimX * dimY * dimZ;
            long expectedLength = 48L + (probeCount * 48L);
            if (data.Length != expectedLength)
            {
                throw new InvalidDataException($"Baked probe volume payload size mismatch: expected {expectedLength} bytes, got {data.Length}.");
            }
        }
    }
}
