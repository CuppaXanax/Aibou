using Aibou.RHI;

namespace Aibou.Rendering;

/// <summary>Describes a texture uploaded through the renderer's content resource cache.</summary>
public readonly struct RendererTexture
{
    /// <summary>Gets the uploaded texture handle.</summary>
    public RHITextureHandle Handle { get; }
    /// <summary>Gets the uploaded texture width.</summary>
    public uint Width { get; }
    /// <summary>Gets the uploaded texture height.</summary>
    public uint Height { get; }

    /// <summary>Creates an invalid renderer texture descriptor.</summary>
    public RendererTexture()
    {
        Handle = default;
        Width = 0;
        Height = 0;
    }

    /// <summary>Creates a renderer texture descriptor.</summary>
    public RendererTexture(RHITextureHandle handle, uint width, uint height)
    {
        Handle = handle;
        Width = width;
        Height = height;
    }

    /// <summary>Gets an invalid texture descriptor.</summary>
    public static RendererTexture Invalid => default;

    /// <summary>Gets whether the texture handle is valid.</summary>
    public bool IsValid => Handle.IsValid && Width > 0 && Height > 0;
}
