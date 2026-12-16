using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Describes a texture or buffer state transition to record before using that resource in another GPU access state.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RhiResourceBarrier
{
    /// <summary>The texture.</summary>
    public readonly RhiTextureHandle Texture;
    /// <summary>The buffer.</summary>
    public readonly RhiBufferHandle Buffer;
    /// <summary>The before.</summary>
    public readonly RhiResourceState Before;
    /// <summary>The after.</summary>
    public readonly RhiResourceState After;

    private RhiResourceBarrier(RhiTextureHandle tex, RhiBufferHandle buf, RhiResourceState before, RhiResourceState after)
    {
        Texture = tex;
        Buffer = buf;
        Before = before;
        After = after;
    }

    /// <summary>Creates a transition for a texture from <paramref name="before"/> to <paramref name="after"/>.</summary>
    public static RhiResourceBarrier Transition(RhiTextureHandle texture, RhiResourceState before, RhiResourceState after) =>
        new(texture, RhiBufferHandle.Invalid, before, after);

    /// <summary>Creates a transition for a buffer from <paramref name="before"/> to <paramref name="after"/>.</summary>
    public static RhiResourceBarrier Transition(RhiBufferHandle buffer, RhiResourceState before, RhiResourceState after) =>
        new(RhiTextureHandle.Invalid, buffer, before, after);
}
