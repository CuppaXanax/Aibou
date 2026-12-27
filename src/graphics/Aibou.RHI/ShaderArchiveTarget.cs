namespace Aibou.RHI;

/// <summary>Identifies the cooked shader archive format selected by an RHI backend.</summary>
public sealed class ShaderArchiveTarget
{
    /// <summary>Creates a shader archive target for a backend.</summary>
    /// <param name="format">The archive format identifier selected by the backend.</param>
    public ShaderArchiveTarget(string format)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        Format = format;
    }

    /// <summary>Gets the backend's archive format identifier.</summary>
    public string Format { get; }
}
