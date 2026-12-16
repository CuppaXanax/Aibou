using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using StbImageSharp;

namespace Aibou.Content.Importers;

/// <summary>Defines the contract for asset importer operations.</summary>
public interface IAssetImporter
{
    /// <summary>Gets the importer identifier used for diagnostics and source-format selection.</summary>
    string Name { get; }
    /// <summary>Reports whether this importer supports the specified asset source.</summary>
    bool CanImport(string uri);
    /// <summary>Loads and imports a model asynchronously, returning the imported asset when complete.</summary>
    Task<AibouModelPackage> ImportModelAsync(string uri, Stream stream, CancellationToken cancellationToken = default);
}
