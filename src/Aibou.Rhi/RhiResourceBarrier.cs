using System.Runtime.InteropServices;

namespace Aibou.Rhi;

[StructLayout(LayoutKind.Sequential)]
public readonly struct RhiResourceBarrier
{
    public readonly RhiTextureHandle Texture;
    public readonly RhiBufferHandle Buffer;
    public readonly RhiResourceState Before;
    public readonly RhiResourceState After;

    private RhiResourceBarrier(RhiTextureHandle tex, RhiBufferHandle buf, RhiResourceState before, RhiResourceState after)
    {
        Texture = tex;
        Buffer = buf;
        Before = before;
        After = after;
    }

    public static RhiResourceBarrier Transition(RhiTextureHandle texture, RhiResourceState before, RhiResourceState after) =>
        new(texture, RhiBufferHandle.Invalid, before, after);

    public static RhiResourceBarrier Transition(RhiBufferHandle buffer, RhiResourceState before, RhiResourceState after) =>
        new(RhiTextureHandle.Invalid, buffer, before, after);
}
