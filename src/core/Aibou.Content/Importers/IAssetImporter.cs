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
    /// <summary>Gets the name.</summary>
    string Name { get; }
    /// <summary>Performs the can import operation.</summary>
    bool CanImport(string uri);
    /// <summary>Performs the import model async operation.</summary>
    Task<AibouModelPackage> ImportModelAsync(string uri, Stream stream, CancellationToken cancellationToken = default);
}
