using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

[AibouShader("AibouVfxDiagnosticsBackground")]
internal static partial class VfxDiagnosticsBackgroundShader
{
    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static VfxDiagnosticsGpuShader.Constants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<Float4> Grid;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<uint> EventCounters;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings DiagnosticsVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        Varyings output;
        output.Position = new Float4(uv * 2.0f - new Float2(1.0f, 1.0f), 0.0f, 1.0f);
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 DiagnosticsPS(Varyings input)
    {
        Float2 pixel = input.Position.xy;
        float chartStart = (float)Constants.OutputWidth * 0.75f;
        if (pixel.x >= chartStart)
        {
            uint row = Min((uint)(pixel.y * 4.0f / (float)Constants.OutputHeight), 3u);
            uint count = EventCounters[row];
            uint capacity = row < 2u ? Constants.EventCapacity : Constants.SpawnCapacity;
            float panelWidth = (float)Constants.OutputWidth - chartStart;
            float x = (pixel.x - chartStart) / panelWidth;
            float fraction = Saturate((float)count / (float)capacity);
            Float3 chartColor = row == 0u ? new Float3(0.05f, 0.68f, 0.95f) :
                row == 1u ? new Float3(0.95f, 0.08f, 0.06f) :
                row == 2u ? new Float3(0.18f, 0.82f, 0.32f) :
                new Float3(1.0f, 0.45f, 0.04f);
            bool withinBar = x >= 0.12f && x <= 0.12f + fraction * 0.78f;
            bool separator = row > 0u && pixel.y * 4.0f / (float)Constants.OutputHeight - (float)row < 0.025f;
            return new Float4(withinBar ? chartColor : separator ? new Float3(0.12f) : new Float3(0.025f, 0.035f, 0.055f), 1.0f);
        }

        uint xIndex = Min((uint)(pixel.x / chartStart * (float)Constants.GridWidth), Constants.GridWidth - 1u);
        uint yRow = Min((uint)(pixel.y / (float)Constants.OutputHeight * (float)Constants.GridHeight), Constants.GridHeight - 1u);
        uint yIndex = Constants.GridHeight - 1u - yRow;
        uint index = (Constants.Slice * Constants.GridHeight + yIndex) * Constants.GridWidth + xIndex;
        Float3 field = Grid[index].xyz;
        Float3 gridColor = Saturate(new Float3(0.375f) + field * (0.375f / Constants.ValueRange));
        return new Float4(gridColor, 1.0f);
    }
}
