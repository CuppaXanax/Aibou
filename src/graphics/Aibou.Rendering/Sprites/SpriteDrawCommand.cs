using Aibou.Rhi;

namespace Aibou.Rendering.Sprites;

internal struct SpriteDrawCommand
{
    public QuadVertex V0;
    public QuadVertex V1;
    public QuadVertex V2;
    public QuadVertex V3;
    public RhiTextureHandle Texture;
    public RhiTextureHandle PaletteTexture;
    public bool IntegerIndices;
    public int PaletteRow;
    public byte PaletteIndexOffset;
    public byte PaletteCycleStart;
    public ushort PaletteCycleLength;
    public bool Index0Transparent;
    public float Depth;
    public int Sequence;
}
