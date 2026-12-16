using Aibou.Audio;
using Aibou.Content;
using Aibou.Content.Importers;
using Aibou.Core.Reload;
using Aibou.Levels;
using Aibou.Levels.Prefabs;
using StbImageSharp;

namespace Aibou.Cooker;

internal static class AssetValidation
{
    private static readonly IAssetImporter[] Importers = [new GltfAssetImporter(), new VrmAssetImporter(), new PmxAssetImporter()];

    public static async Task ValidateAsync(string path, byte[] bytes)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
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
    }
}
