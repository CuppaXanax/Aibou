using Aibou.Drawing;

namespace Aibou.Drawing.Fonts;

/// <summary>An installed TrueType font discovered by the current operating system.</summary>
public sealed class DrawingSystemFont
{
    private readonly string _fontFile;

    internal DrawingSystemFont(string familyName, string fontFile)
    {
        FamilyName = familyName;
        _fontFile = fontFile;
    }

    /// <summary>Gets the font's family name.</summary>
    public string FamilyName { get; }

    /// <summary>Opens an independent face backed by the installed font file.</summary>
    public TrueTypeFontFace OpenFace()
    {
        using FileStream stream = File.OpenRead(_fontFile);
        return new TrueTypeFontFace(stream);
    }
}
