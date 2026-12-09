using Aibou.Content;
using Aibou.Content.Importers;

namespace Aibou.Samples.ReferenceApp;

/// <summary>
/// Independently implemented content provider registered by the application
/// without modifying Aibou.Content. Serves procedural glTF 2.0 assets asynchronously.
/// </summary>
public sealed class ProceduralAssetContentProvider : IContentProvider
{
    public string Name => "ProceduralVirtualProvider";

    public bool CanHandle(string uri) =>
        uri.StartsWith("aibou-proc://", StringComparison.OrdinalIgnoreCase);

    public async Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
    {
        // Simulate real async I/O latency while rendering continues smoothly
        await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        byte[] glb = SampleAssetGenerator.GeneratePbrGltf2Glb();
        return new MemoryStream(glb, writable: false);
    }
}
