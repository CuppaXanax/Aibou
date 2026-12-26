using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Describes a runtime RHI GPU texture resource.</summary>
/// <param name="Width">The texture width in texels.</param>
/// <param name="Height">The texture height in texels.</param>
/// <param name="Format">The pixel format.</param>
/// <param name="Usage">The allowed texture usage flags.</param>
/// <param name="MipLevels">The number of mipmap levels.</param>
/// <param name="ArraySize">The number of array slices.</param>
/// <param name="DebugName">An optional debug label for graphics diagnostics.</param>
/// <param name="SampleCount">The number of samples per texel (1, 2, 4, or 8).</param>
/// <remarks>
/// Pass this descriptor to <see cref="IRhiDevice.CreateTexture"/> to allocate a texture and obtain its
/// <see cref="RhiTextureHandle"/>. Shader declarations and graph expressions do not allocate textures.
/// <see cref="ArraySize"/> counts independent 2D slices, not the depth of a 3D volume.
/// </remarks>
public readonly record struct RhiTextureDesc(
    uint Width,
    uint Height,
    RhiFormat Format,
    RhiTextureUsage Usage,
    uint MipLevels = 1,
    uint ArraySize = 1,
    string? DebugName = null,
    uint SampleCount = 1);
