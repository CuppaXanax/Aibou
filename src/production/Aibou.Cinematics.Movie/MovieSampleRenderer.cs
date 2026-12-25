namespace Aibou.Cinematics.Movie;

/// <summary>Renders one sample into row-major, linear, straight-alpha RGBA16F pixels.</summary>
/// <remarks>The returned memory is consumed immediately and must not be modified until the callback completes.</remarks>
public delegate ValueTask<ReadOnlyMemory<Half>> MovieSampleRenderer(
    MovieSampleContext context,
    int width,
    int height,
    CancellationToken cancellationToken);
