namespace Aibou.Drawing.Fonts;

/// <summary>Maps a Unicode code-point range to a font subset stored by an <see cref="Aibou.Content.IContentProvider"/>.</summary>
public sealed class DrawingFontUnicodeSubset
{
    /// <summary>Creates a subset mapping for an inclusive Unicode code-point range.</summary>
    public DrawingFontUnicodeSubset(int startCodePoint, int endCodePoint, string uri)
    {
        if ((uint)startCodePoint > 0x10ffff || (uint)endCodePoint > 0x10ffff || startCodePoint > endCodePoint)
        {
            throw new ArgumentOutOfRangeException(nameof(startCodePoint), "The subset must describe an ordered Unicode code-point range.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        if (Path.IsPathRooted(uri) || uri[0] is '/' or '\\' ||
            global::System.Uri.TryCreate(uri, UriKind.Absolute, out global::System.Uri? absoluteUri) && absoluteUri.IsFile ||
            uri.Split('/').Any(static part => part is "." or ".."))
        {
            throw new ArgumentException("Font subset URIs must be logical content URIs, not absolute file paths or traversal paths.", nameof(uri));
        }

        StartCodePoint = startCodePoint;
        EndCodePoint = endCodePoint;
        Uri = uri;
    }

    /// <summary>Gets the first code point in the inclusive range.</summary>
    public int StartCodePoint { get; }
    /// <summary>Gets the last code point in the inclusive range.</summary>
    public int EndCodePoint { get; }
    /// <summary>Gets the logical content URI containing this range's font subset.</summary>
    public string Uri { get; }
}
