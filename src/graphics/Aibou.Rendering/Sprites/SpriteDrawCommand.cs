using Aibou.Rendering.Ui;
using Aibou.Rhi;

namespace Aibou.Rendering.Sprites;

internal struct SpriteDrawCommand
{
    public UiVertex V0;
    public UiVertex V1;
    public UiVertex V2;
    public UiVertex V3;
    public RhiTextureHandle Texture;
    public RhiTextureHandle PaletteTexture;
    public bool IntegerIndices;
    public float Depth;
    public int Sequence;
}
