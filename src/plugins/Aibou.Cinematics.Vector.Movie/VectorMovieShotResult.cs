namespace Aibou.Cinematics.Vector.Movie;

/// <summary>Per-shot frame paths and cache decision from a vector movie export.</summary>
public sealed class VectorMovieShotResult
{
    /// <summary>Creates a per-shot export result.</summary>
    internal VectorMovieShotResult(string id, string symbol, IReadOnlyList<string> framePaths, string contentFingerprint, bool reused)
    {
        Id = id;
        Symbol = symbol;
        FramePaths = framePaths;
        ContentFingerprint = contentFingerprint;
        Reused = reused;
    }

    /// <summary>Gets the shot identifier.</summary>
    public string Id { get; }
    /// <summary>Gets the shot's root symbol identifier.</summary>
    public string Symbol { get; }
    /// <summary>Gets the generated PNG paths in shot-local frame order.</summary>
    public IReadOnlyList<string> FramePaths { get; }
    /// <summary>Gets the SHA-256 input fingerprint used for the cache decision.</summary>
    public string ContentFingerprint { get; }
    /// <summary>Gets whether verified cached PNGs were reused.</summary>
    public bool Reused { get; }
}
