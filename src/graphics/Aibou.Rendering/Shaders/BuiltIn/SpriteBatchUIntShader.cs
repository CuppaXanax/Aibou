using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>Palette lookup for sprites stored as unsigned eight-bit indices.</summary>
[AibouShader(Name = "AibouSpriteUInt", HlslPath = "Hlsl/Passes/SpriteBatchUInt.hlsl", WgslPath = "Wgsl/Passes/SpriteBatchUInt.wgsl")]
internal static partial class SpriteBatchUIntShader
{
    [ConstantBuffer]
    [HlslBinding(0)]
    [WgslBinding(0, 0, HasDynamicOffset = true)]
    private static SpriteConstants Constants;

    [HlslBinding(0, 3)]
    private static GpuBindlessArray<GpuTexture2D<uint>> BindlessIndices;

    [HlslBinding(0, 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> BindlessPalettes;

    [WgslBinding(1, 9, SampleType = ShaderBindingSampleType.Uint)]
    private static GpuTexture2D<uint> IndexTexture;

    [WgslBinding(1, 8)]
    private static GpuTexture2D<Float4> PaletteTexture;

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 SpriteUIntPS(VSOut input)
    {
        UInt2 dimensions = ShaderTarget.IsWgsl ? IndexTexture.GetDimensions()
            : BindlessIndices[ShaderMath.NonUniform(Constants.TextureIndex)].GetDimensions();
        int x = (int)ShaderMath.Clamp(ShaderMath.Floor(input.TexCoord.x * (float)dimensions.x), 0.0f, (float)dimensions.x - 1.0f);
        int y = (int)ShaderMath.Clamp(ShaderMath.Floor(input.TexCoord.y * (float)dimensions.y), 0.0f, (float)dimensions.y - 1.0f);
        uint index = ShaderTarget.IsWgsl ? IndexTexture.Load(new Int3(x, y, 0))
            : BindlessIndices[ShaderMath.NonUniform(Constants.TextureIndex)].Load(new Int3(x, y, 0));
        if (index == 0u && Constants.Index0Transparent != 0u) return new Float4(0.0f);
        uint cycleStart = Constants.PaletteCycleRange & 255u;
        uint cycleLength = Constants.PaletteCycleRange >> 8;
        if (cycleLength > 0u && index >= cycleStart && index < cycleStart + cycleLength)
            index = cycleStart + ((index - cycleStart + Constants.PaletteIndexOffset) % cycleLength);
        uint paletteIndex = (Constants.SamplerMode >> 3) & 0x07ffffffu;
        UInt2 paletteSize = ShaderTarget.IsWgsl ? PaletteTexture.GetDimensions()
            : BindlessPalettes[ShaderMath.NonUniform(paletteIndex)].GetDimensions();
        index = ShaderMath.Min(index, ShaderMath.Max(paletteSize.x, 1u) - 1u);
        int row = (int)ShaderMath.Min(Constants.PaletteRow, paletteSize.y - 1u);
        Float4 color = ShaderTarget.IsWgsl ? PaletteTexture.Load(new Int3((int)index, row, 0))
            : BindlessPalettes[ShaderMath.NonUniform(paletteIndex)].Load(new Int3((int)index, row, 0));
        return color * input.Color;
    }

    /// <summary>Shared eight-word per-draw sprite payload.</summary>
    internal struct SpriteConstants
    {
        public uint TextureIndex;
        public float InvWidth;
        public float InvHeight;
        public uint SamplerMode;
        public uint PaletteRow;
        public uint PaletteIndexOffset;
        public uint Index0Transparent;
        public uint PaletteCycleRange;
    }

    /// <summary>Interpolated sprite input.</summary>
    internal struct VSOut
    {
        [SvPosition] public Float4 Position;
        public Float2 TexCoord;
        public Float4 Color;
    }
}
