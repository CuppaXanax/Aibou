using Aibou.Rhi;

namespace Aibou.Vfx;

/// <summary>Binding helpers for externally owned color and depth textures.</summary>
public static class VfxTextureBindings
{
    /// <summary>Binds a caller-owned sampled color texture.</summary>
    public static void BindTexture2D(IRhiCommandList commands, uint group, uint slot, RhiTextureHandle texture)
    {
        ArgumentNullException.ThrowIfNull(commands);
        if (!texture.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(texture));
        }
        commands.SetShaderTexture(group, slot, texture);
    }

    /// <summary>Binds a caller-owned sampled depth texture.</summary>
    public static void BindDepthTexture2D(IRhiCommandList commands, uint group, uint slot, RhiTextureHandle texture)
    {
        ArgumentNullException.ThrowIfNull(commands);
        if (!texture.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(texture));
        }
        commands.SetShaderTexture(group, slot, texture);
    }
}
