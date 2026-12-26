using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Benchmarks;

[AibouShader(Name = "GpuDrivenProps")]
[ShaderProgram("Clear", ShaderProgramKind.Compute, nameof(ClearCS))]
[ShaderProgram("Cull", ShaderProgramKind.Compute, nameof(CullCS))]
[ShaderProgram("Draw", ShaderProgramKind.Graphics, nameof(PropVS), nameof(PropPS))]
internal static partial class GpuDrivenPropsShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static PropConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<PropInstance> AllProps;

    [ShaderBinding(0, 2)]
    private static GpuRwStructuredBuffer<PropInstance> VisibleProps;

    [ShaderBinding(0, 3)]
    private static GpuRwStructuredBuffer<uint> DrawArgs;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void ClearCS([SvDispatchThreadId] UInt3 id)
    {
        if (id.x == 0u)
        {
            DrawArgs[0] = Constants.IndexCount;
            DrawArgs[1] = 0u;
            DrawArgs[2] = 0u;
            DrawArgs[3] = 0u;
            DrawArgs[4] = 0u;
        }
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void CullCS([SvDispatchThreadId] UInt3 id)
    {
        if (id.x >= Constants.TotalInstances)
        {
            return;
        }

        PropInstance prop = AllProps[id.x];
        Float4 clip = ShaderMath.Mul(new Float4(prop.PosRadius.xyz, 1f), Constants.ViewProj);
        float extent = clip.w + prop.PosRadius.w * 2f;
        if (clip.w <= -prop.PosRadius.w
            || ShaderMath.Abs(clip.x) > extent
            || ShaderMath.Abs(clip.y) > extent
            || clip.z < 0f
            || clip.z > extent)
        {
            return;
        }

        GpuInterlocked.Add(ref DrawArgs[1], 1u, out uint slot);
        VisibleProps[slot] = prop;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VertexOutput PropVS(VertexInput input, [SvInstanceId] uint instanceId)
    {
        PropInstance prop = AllProps[instanceId];
        Float3 worldPosition = input.Position * prop.ColorScale.w + prop.PosRadius.xyz;
        return new VertexOutput
        {
            Pos = ShaderMath.Mul(new Float4(worldPosition, 1f), Constants.ViewProj),
            Norm = input.Normal,
            Col = prop.ColorScale.xyz,
        };
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget(0)]
    public static Float4 PropPS(VertexOutput input)
    {
        float ndl = ShaderMath.Max(
            ShaderMath.Dot(ShaderMath.Normalize(input.Norm), ShaderMath.Normalize(new Float3(0.4f, 0.8f, 0.5f))),
            0.2f);
        return new Float4(input.Col * ndl, 1f);
    }

    internal struct PropConstants
    {
        public Float4x4 ViewProj;
        public uint TotalInstances;
        public uint IndexCount;
        public uint Pad0;
        public uint Pad1;
    }

    internal struct PropInstance
    {
        public Float4 PosRadius;
        public Float4 ColorScale;
    }

    internal struct VertexInput
    {
        [VertexInput("POSITION")]
        public Float3 Position;
        [VertexInput("NORMAL")]
        public Float3 Normal;
        [VertexInput("TEXCOORD", 0)]
        public Float2 UV;
        [VertexInput("TANGENT")]
        public Float4 Tangent;
        [VertexInput("BLENDINDICES")]
        public UInt4 Bones;
        [VertexInput("BLENDWEIGHT")]
        public Float4 Weights;
    }

    internal struct VertexOutput
    {
        [SvPosition]
        public Float4 Pos;
        public Float3 Norm;
        public Float3 Col;
    }
}
