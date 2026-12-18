using System.Text.Json;

namespace Aibou.Content.Pak;

/// <summary>Describes the version 1 package layout consumed by runtime content sources.</summary>
public sealed record PakContentManifest(
    int AibouCookVersion,
    string Target,
    PakContentPackage[] Packages,
    PakContentAsset[] Assets,
    PakContentLevel[] Levels)
{
    /// <summary>Serializes a package manifest as canonical UTF-8 JSON.</summary>
    public static byte[] Serialize(PakContentManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.SerializeToUtf8Bytes(manifest, PakManifestJsonContext.Default.PakContentManifest);
    }

    /// <summary>Reads and validates a package manifest from UTF-8 JSON.</summary>
    public static PakContentManifest Deserialize(ReadOnlySpan<byte> utf8Json)
    {
        PakContentManifest? manifest = JsonSerializer.Deserialize(utf8Json, PakManifestJsonContext.Default.PakContentManifest);
        if (manifest is not { AibouCookVersion: 1, Packages: not null, Assets: not null, Levels: not null })
        {
            throw new InvalidDataException("Content package manifest is not a valid Aibou v1 manifest.");
        }

        var packageNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (PakContentPackage package in manifest.Packages)
        {
            if (package is null || string.IsNullOrWhiteSpace(package.Sha256))
            {
                throw new InvalidDataException("Content package manifest contains an incomplete package record.");
            }

            ValidateRelativePath(package.FileName, "package file");
            bool validHash;
            try
            {
                validHash = Convert.FromHexString(package.Sha256).Length == 32;
            }
            catch (FormatException)
            {
                validHash = false;
            }

            if (!validHash || !packageNames.Add(package.FileName))
            {
                throw new InvalidDataException($"Invalid or duplicate package file '{package.FileName}'.");
            }
        }

        var assetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PakContentAsset asset in manifest.Assets)
        {
            if (asset is null)
            {
                throw new InvalidDataException("Content package manifest contains a null asset record.");
            }

            ValidateRelativePath(asset.Path, "asset path");
            if (!packageNames.Contains(asset.PackageFile) || !assetPaths.Add(asset.Path))
            {
                throw new InvalidDataException($"Invalid or duplicate package asset '{asset.Path}'.");
            }
        }

        foreach (PakContentLevel level in manifest.Levels)
        {
            if (level is null)
            {
                throw new InvalidDataException("Content package manifest contains a null level record.");
            }

            if (string.IsNullOrWhiteSpace(level.LevelUri) || level.PackageFiles is null ||
                level.PackageFiles.Any(file => !packageNames.Contains(file)))
            {
                throw new InvalidDataException($"Invalid package mapping for level '{level.LevelUri}'.");
            }
        }

        return manifest;
    }

    private static void ValidateRelativePath(string path, string kind)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) ||
            (path.Length > 1 && char.IsLetter(path[0]) && path[1] == ':') ||
            path.Replace('\\', '/').Split('/').Any(static part => part is "" or "." or ".."))
        {
            throw new InvalidDataException($"Invalid {kind} '{path}'.");
        }
    }
}

