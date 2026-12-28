using System.Numerics;

namespace Aibou.Rendering.Sprites;

/// <summary>
/// Provides an embedded 8x8 monospace bitmap font covering printable ASCII characters (32 through 126)
/// packed into a 128x64 RGBA8 atlas texture (16x8 glyph cells).
/// </summary>
internal static class SpriteFontAtlas
{
    /// <summary>
    /// Gets the pixel width and height of each glyph cell.
    /// </summary>
    public const int GlyphSize = 8;

    /// <summary>
    /// Gets the number of glyph columns in the atlas.
    /// </summary>
    public const int Columns = 16;

    /// <summary>
    /// Gets the number of glyph rows in the atlas.
    /// </summary>
    public const int Rows = 8;

    /// <summary>
    /// Gets the width of the generated RGBA8 font atlas texture in pixels.
    /// </summary>
    public const uint AtlasWidth = Columns * GlyphSize;

    /// <summary>
    /// Gets the height of the generated RGBA8 font atlas texture in pixels.
    /// </summary>
    public const uint AtlasHeight = Rows * GlyphSize;

    // 95 printable ASCII glyphs (32..126), each packed as 8 rows of 8 bits (MSB = leftmost pixel, row 0 = top).
    private static readonly ulong[] Glyphs =
    [
        0x0000000000000000UL, // 32 ' '
        0x1818181818001800UL, // 33 '!'
        0x6C6C240000000000UL, // 34 '"'
        0x6C6CFE6CFE6C6C00UL, // 35 '#'
        0x183E603C067C1800UL, // 36 '$'
        0x00C6CC183066C600UL, // 37 '%'
        0x386C3876DCCC7600UL, // 38 '&'
        0x1818300000000000UL, // 39 '''
        0x0C18303030180C00UL, // 40 '('
        0x30180C0C0C183000UL, // 41 ')'
        0x00663CFF3C660000UL, // 42 '*'
        0x0018187E18180000UL, // 43 '+'
        0x0000000000181830UL, // 44 ','
        0x0000007E00000000UL, // 45 '-'
        0x0000000000181800UL, // 46 '.'
        0x060C183060C08000UL, // 47 '/'
        0x7CC6CED6E6C67C00UL, // 48 '0'
        0x1838181818187E00UL, // 49 '1'
        0x7CC6061C3066FE00UL, // 50 '2'
        0x7CC6063C06C67C00UL, // 51 '3'
        0x1C3C6CCCFE0C1E00UL, // 52 '4'
        0xFEC0FC0606C67C00UL, // 53 '5'
        0x3860C0FCC6C67C00UL, // 54 '6'
        0xFEC60C1830303000UL, // 55 '7'
        0x7CC6C67CC6C67C00UL, // 56 '8'
        0x7CC6C67E060C7800UL, // 57 '9'
        0x0018180000181800UL, // 58 ':'
        0x0018180000181830UL, // 59 ';'
        0x060C1830180C0600UL, // 60 '<'
        0x00007E007E000000UL, // 61 '='
        0x6030180C18306000UL, // 62 '>'
        0x7CC60C1818001800UL, // 63 '?'
        0x7CC6DEDEDEC07C00UL, // 64 '@'
        0x386CC6C6FEC6C600UL, // 65 'A'
        0xFCC6C6FCC6C6FC00UL, // 66 'B'
        0x3C66C0C0C0663C00UL, // 67 'C'
        0xF86C6666666CF800UL, // 68 'D'
        0xFEC2C0F8C0C2FE00UL, // 69 'E'
        0xFEC2C0F8C0C0C000UL, // 70 'F'
        0x3C66C0CEC6663E00UL, // 71 'G'
        0xC6C6C6FEC6C6C600UL, // 72 'H'
        0x3C18181818183C00UL, // 73 'I'
        0x1E0C0C0CCCCC7800UL, // 74 'J'
        0xE6666C786C66E600UL, // 75 'K'
        0xF06060606266FE00UL, // 76 'L'
        0xC6EEFED6C6C6C600UL, // 77 'M'
        0xC6E6F6DECEC6C600UL, // 78 'N'
        0x7CC6C6C6C6C67C00UL, // 79 'O'
        0xFC66667C6060F000UL, // 80 'P'
        0x7CC6C6C6D6DE7C06UL, // 81 'Q'
        0xFC66667C6C66E600UL, // 82 'R'
        0x7CC660380CC67C00UL, // 83 'S'
        0x7E5A181818183C00UL, // 84 'T'
        0xC6C6C6C6C6C67C00UL, // 85 'U'
        0xC6C6C6C66C381000UL, // 86 'V'
        0xC6C6C6D6FEEEC600UL, // 87 'W'
        0xC6C66C386CC6C600UL, // 88 'X'
        0x6666663C18183C00UL, // 89 'Y'
        0xFE860C183062FE00UL, // 90 'Z'
        0x3C30303030303C00UL, // 91 '['
        0xC06030180C060200UL, // 92 '\'
        0x3C0C0C0C0C0C3C00UL, // 93 ']'
        0x10386CC600000000UL, // 94 '^'
        0x00000000000000FFUL, // 95 '_'
        0x30180C0000000000UL, // 96 '`'
        0x0000780C7CCC7600UL, // 97 'a'
        0xE0607C666666DC00UL, // 98 'b'
        0x00007CC6C0C67C00UL, // 99 'c'
        0x1C0C7CCCCC760000UL, // 100 'd'
        0x00007CC6FEC07C00UL, // 101 'e'
        0x386C60F86060F000UL, // 102 'f'
        0x000076CCCCCC7C0CF8UL & 0xFFFFFFFFFFFFFFFFUL, // 103 'g' (trimmed to 8 rows below)
        0xE0606C766666E600UL, // 104 'h'
        0x1800381818183C00UL, // 105 'i'
        0x06000E060666663CUL, // 106 'j'
        0xE060666C786CE600UL, // 107 'k'
        0x3818181818183C00UL, // 108 'l'
        0x0000CCFED6C6C600UL, // 109 'm'
        0x0000DC6666666600UL, // 110 'n'
        0x00007CC6C6C67C00UL, // 111 'o'
        0x0000DC66667C60F0UL, // 112 'p'
        0x000076CCCC7C0C1EUL, // 113 'q'
        0x0000DC766060F000UL, // 114 'r'
        0x00007CC07C06FC00UL, // 115 's'
        0x1030FC3030341800UL, // 116 't'
        0x0000CCCCCCCE7600UL, // 117 'u'
        0x0000C6C66C381000UL, // 118 'v'
        0x0000C6C6D6FE6C00UL, // 119 'w'
        0x0000C66C386CC600UL, // 120 'x'
        0x0000C6C6C67E067CUL, // 121 'y'
        0x0000FE4C1832FE00UL, // 122 'z'
        0x0E18187018180E00UL, // 123 '{'
        0x1818180018181800UL, // 124 '|'
        0x7018180E18187000UL, // 125 '}'
        0x76DC000000000000UL, // 126 '~'
    ];

    /// <summary>
    /// Rasterizes the embedded 8x8 bitmap font into an RGBA8 texture buffer of size <see cref="AtlasWidth"/> by <see cref="AtlasHeight"/>.
    /// Lit glyph pixels are written as opaque white <c>(255, 255, 255, 255)</c>; background pixels are transparent white <c>(255, 255, 255, 0)</c>.
    /// </summary>
    public static byte[] BuildAtlasRgba()
    {
        var rgba = new byte[AtlasWidth * AtlasHeight * 4];
        for (int g = 0; g < Glyphs.Length; g++)
        {
            ulong bits = g == ('g' - 32) ? 0x0076CCCC7C0C7800UL : Glyphs[g];
            int cellX = (g % Columns) * GlyphSize;
            int cellY = (g / Columns) * GlyphSize;

            for (int row = 0; row < GlyphSize; row++)
            {
                byte rowBits = (byte)((bits >> ((7 - row) * 8)) & 0xFF);
                for (int col = 0; col < GlyphSize; col++)
                {
                    bool lit = ((rowBits >> (7 - col)) & 1) != 0;
                    int px = cellX + col;
                    int py = cellY + row;
                    int idx = (py * (int)AtlasWidth + px) * 4;
                    rgba[idx + 0] = 255;
                    rgba[idx + 1] = 255;
                    rgba[idx + 2] = 255;
                    rgba[idx + 3] = lit ? (byte)255 : (byte)0;
                }
            }
        }
        return rgba;
    }

    /// <summary>
    /// Computes normalized atlas UV bounds for the specified ASCII character.
    /// Unsupported characters fall back to <c>'?'</c>.
    /// </summary>
    public static void GetGlyphUv(char c, out Vector2 uvMin, out Vector2 uvMax)
    {
        int index = c is >= ' ' and <= '~' ? (c - ' ') : ('?' - ' ');
        int col = index % Columns;
        int row = index / Columns;

        const float invCols = 1.0f / Columns;
        const float invRows = 1.0f / Rows;
        const float halfTexelU = 0.5f / AtlasWidth;
        const float halfTexelV = 0.5f / AtlasHeight;

        uvMin = new Vector2(col * invCols + halfTexelU, row * invRows + halfTexelV);
        uvMax = new Vector2((col + 1) * invCols - halfTexelU, (row + 1) * invRows - halfTexelV);
    }
}
