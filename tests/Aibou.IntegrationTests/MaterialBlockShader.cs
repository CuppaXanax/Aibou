using Aibou.Shaders;
using static Aibou.Rendering.Authoring.MaterialResources;

namespace Aibou.IntegrationTests;

[AibouShader("MaterialBlock", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class MaterialBlockShader
{
    internal struct ConstantsData
    {
        public uint Block;
        public uint ResultIndex;
        public int Albedo;
        public int Mask;
        public int Sampler;
        public int Palette;
        public int Weathering;
        public uint Padding1;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ConstantsData Constants;

    [ShaderBinding(1, 0, Space = 2, BindlessIndexField = "Constants.ResultIndex")]
    private static GpuRwTexture2D<Float4> Result;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(1, 1, 1)]
    public static void MaterialCS([SvDispatchThreadId] UInt3 id)
    {
        uint block = Constants.Block;
        Float2 uv = new Float2(1.125f, 0.5f);
        Float4 color = SampleTexture(block, Constants.Albedo, Constants.Sampler, uv, 0f);
        Float4 mask = SampleTexture(block, Constants.Mask, Constants.Sampler, uv, 0f);
        Float4 rust = ReadBufferRow(block, Constants.Palette, 0u);
        float t = mask.x * ReadRow(block, Constants.Weathering).x;
        Result.Store(new UInt2(id.x, id.y), color * (1f - t) + rust * t);
    }
}
