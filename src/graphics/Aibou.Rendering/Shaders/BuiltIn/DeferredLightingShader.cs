using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.Lighting.BrdfModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.BuiltIn;

[AibouShader("AibouDeferred")]
internal static partial class DeferredLightingShader
{
    internal struct Parameters
    {
        public uint NormalIndex;
        public uint BaseIndex;
        public uint ViewIndex;
        public uint IncidentIndex;
        public Float4 Light;
    }

    [ConstantBuffer, ShaderBinding(0, 0, DynamicOffset = true)]
    private static Parameters Constants;
    [ShaderBinding(1, 0, BindlessIndexField = "Constants.NormalIndex")]
    private static GpuTexture2D<Float4> NormalDepth;
    [ShaderBinding(1, 1, BindlessIndexField = "Constants.BaseIndex")]
    private static GpuTexture2D<Float4> BaseMetal;
    [ShaderBinding(1, 2, BindlessIndexField = "Constants.ViewIndex")]
    private static GpuTexture2D<Float4> ViewRoughness;
    [ShaderBinding(1, 3, BindlessIndexField = "Constants.IncidentIndex")]
    private static GpuTexture2D<Float4> Incident;

    internal struct Vertex
    {
        [SvPosition] public Float4 Position;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static Vertex DeferredVS([SvVertexId] uint id)
    {
        Float2 uv = new Float2((id << 1) & 2u, id & 2u);
        Vertex output;
        output.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 DeferredPS(Vertex input)
    {
        Int3 pixel = new Int3((int)input.Position.x, (int)input.Position.y, 0);
        Float4 incident = Incident.Load(pixel);
        if (incident.w == 0.0f)
        {
            return new Float4(0.0f);
        }
        Float4 albedo = BaseMetal.Load(pixel);
        Float4 view = ViewRoughness.Load(pixel);
        Float3 normal = Normalize(NormalDepth.Load(pixel).xyz);
        Float3 response = EvaluateBrdf(normal, Normalize(view.xyz), Normalize(Constants.Light.xyz),
            albedo.xyz, albedo.w, view.w);
        return new Float4(response * incident.xyz, 0.0f);
    }
}
