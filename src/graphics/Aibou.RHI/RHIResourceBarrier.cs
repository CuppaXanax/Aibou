using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Describes a texture or buffer state transition to record before using that resource in another GPU access state.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RHIResourceBarrier
{
    /// <summary>The texture.</summary>
    public readonly RHITextureHandle Texture;
    /// <summary>The buffer.</summary>
    public readonly RHIBufferHandle Buffer;
    /// <summary>The before.</summary>
    public readonly RHIResourceState Before;
    /// <summary>The after.</summary>
    public readonly RHIResourceState After;

    private RHIResourceBarrier(RHITextureHandle tex, RHIBufferHandle buf, RHIResourceState before, RHIResourceState after)
    {
        Texture = tex;
        Buffer = buf;
        Before = before;
        After = after;
    }

    /// <summary>Creates a transition for a texture from <paramref name="before"/> to <paramref name="after"/>.</summary>
    public static RHIResourceBarrier Transition(RHITextureHandle texture, RHIResourceState before, RHIResourceState after) =>
        new(texture, RHIBufferHandle.Invalid, before, after);

    /// <summary>Creates a transition for a buffer from <paramref name="before"/> to <paramref name="after"/>.</summary>
    public static RHIResourceBarrier Transition(RHIBufferHandle buffer, RHIResourceState before, RHIResourceState after) =>
        new(RHITextureHandle.Invalid, buffer, before, after);
}
