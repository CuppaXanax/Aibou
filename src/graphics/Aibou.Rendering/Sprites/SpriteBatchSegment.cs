using Aibou.Rhi;

namespace Aibou.Rendering.Sprites;

internal struct SpriteBatchSegment
{
    public RhiTextureHandle Texture;
    public int StartQuad;
    public int QuadCount;
}
