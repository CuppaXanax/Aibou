#pragma warning disable AIBOU084 // Built-in sprite shader annotations define stable resource binding contracts.
using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>Palette lookup for sprites stored as unsigned eight-bit indices.</summary>
[AibouShader("AibouSpriteUInt", LogicalPath = "Passes/SpriteBatchUInt")]
internal static partial class SpriteBatchUIntShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static SpriteConstants Constants;

    [ShaderBinding(1, 9, Space = 3, SampleType = ShaderBindingSampleType.Uint, BindlessIndexField = "Constants.TextureIndex")]
    private static GpuTexture2D<uint> IndexTexture;

    [ShaderBinding(1, 8, Space = 1, BindlessIndexField = "(Constants.SamplerMode >> 3) & 0x07ffffffu")]
    private static GpuTexture2D<Float4> PaletteTexture;

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 SpriteUIntPS(VSOut input)
    {
        UInt2 dimensions = IndexTexture.GetDimensions();
        int x = (int)ShaderMath.Clamp(ShaderMath.Floor(input.TexCoord.x * (float)dimensions.x), 0.0f, (float)dimensions.x - 1.0f);
        int y = (int)ShaderMath.Clamp(ShaderMath.Floor(input.TexCoord.y * (float)dimensions.y), 0.0f, (float)dimensions.y - 1.0f);
        uint index = IndexTexture.Load(new Int3(x, y, 0));
        if (index == 0u && Constants.Index0Transparent != 0u)
        {
            return new Float4(0.0f);
        }

        uint cycleStart = Constants.PaletteCycleRange & 255u;
        uint cycleLength = Constants.PaletteCycleRange >> 8;
        if (cycleLength > 0u && index >= cycleStart && index < cycleStart + cycleLength)
        {
            index = cycleStart + ((index - cycleStart + Constants.PaletteIndexOffset) % cycleLength);
        }

        UInt2 paletteSize = PaletteTexture.GetDimensions();
        index = ShaderMath.Min(index, ShaderMath.Max(paletteSize.x, 1u) - 1u);
        int row = (int)ShaderMath.Min(Constants.PaletteRow, paletteSize.y - 1u);
        Float4 color = PaletteTexture.Load(new Int3((int)index, row, 0));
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
