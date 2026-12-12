using Aibou.Rhi;

namespace Aibou.Rendering.Sprites;

internal struct SpriteBatchSegment
{
    public RhiTextureHandle Texture;
    public RhiTextureHandle PaletteTexture;
    public bool IntegerIndices;
    public int StartQuad;
    public int QuadCount;
}
