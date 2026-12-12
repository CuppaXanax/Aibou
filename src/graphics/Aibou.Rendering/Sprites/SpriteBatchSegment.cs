using Aibou.Rhi;

namespace Aibou.Rendering.Sprites;

internal struct SpriteBatchSegment
{
    public RhiTextureHandle Texture;
    public RhiTextureHandle PaletteTexture;
    public int PaletteRow;
    public byte PaletteIndexOffset;
    public byte PaletteCycleStart;
    public ushort PaletteCycleLength;
    public bool Index0Transparent;
    public bool IntegerIndices;
    public int StartQuad;
    public int QuadCount;
}
