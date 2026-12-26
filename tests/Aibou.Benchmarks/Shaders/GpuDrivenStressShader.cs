using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Benchmarks;

[AibouShader(Name = "GpuDrivenStress")]
[ShaderProgram("BuildHiZ", ShaderProgramKind.Compute, nameof(BuildHiZCS))]
[ShaderProgram("ClearArgs", ShaderProgramKind.Compute, nameof(ClearArgsCS))]
[ShaderProgram("Cull", ShaderProgramKind.Compute, nameof(CullCS))]
[ShaderProgram("Draw", ShaderProgramKind.Graphics, nameof(InstancedVS), nameof(InstancedPS))]
internal static partial class GpuDrivenStressShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static CullConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<GpuInstance> AllInstances;

    [ShaderBinding(0, 2)]
    private static GpuRwStructuredBuffer<GpuInstance> VisibleInstances;

    [ShaderBinding(0, 3)]
    private static GpuRwStructuredBuffer<uint> IndirectArgs;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void BuildHiZCS([SvDispatchThreadId] UInt3 dtid)
    {
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void ClearArgsCS([SvDispatchThreadId] UInt3 dtid)
    {
        if (dtid.x == 0u)
        {
            IndirectArgs[0] = Constants.IndexCount;
            IndirectArgs[1] = 0u;
            IndirectArgs[2] = 0u;
            IndirectArgs[3] = 0u;
            IndirectArgs[4] = 0u;
        }
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void CullCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint index = dtid.x;
        if (index >= Constants.TotalInstances)
        {
            return;
        }

        GpuInstance instance = AllInstances[index];
        Float4 clip = ShaderMath.Mul(
            new Float4(instance.PositionAndRadius.xyz, 1f),
            Constants.ViewProj);
        float radius = instance.PositionAndRadius.w;
        float extent = clip.w + radius * 2f;
        if (clip.w <= -radius
            || ShaderMath.Abs(clip.x) > extent
            || ShaderMath.Abs(clip.y) > extent
            || clip.z < -radius
            || clip.z > extent)
        {
            return;
        }

        GpuInterlocked.Add(ref IndirectArgs[1], 1u, out uint outputIndex);
        VisibleInstances[outputIndex] = instance;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VertexOutput InstancedVS(VertexInput input, [SvInstanceId] uint instanceId)
    {
        GpuInstance instance = AllInstances[instanceId];
        Float3 worldPosition = input.Position * instance.ColorAndScale.w + instance.PositionAndRadius.xyz;
        return new VertexOutput
        {
            Position = ShaderMath.Mul(new Float4(worldPosition, 1f), Constants.ViewProj),
            Normal = input.Normal,
            Color = instance.ColorAndScale.xyz,
        };
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget(0)]
    public static Float4 InstancedPS(VertexOutput input)
    {
        Float3 normal = ShaderMath.Normalize(input.Normal);
        Float3 light = ShaderMath.Normalize(new Float3(0.5f, 0.8f, 0.4f));
        float diffuse = ShaderMath.Max(ShaderMath.Dot(normal, light), 0.15f);
        return new Float4(input.Color * diffuse, 1f);
    }

    internal struct CullConstants
    {
        public Float4x4 ViewProj;
        public Float4 CameraPos;
        public uint TotalInstances;
        public uint IndexCount;
        public uint EnableHiZ;
        public uint HiZSrvIndex;
        public uint HiZWidth;
        public uint HiZHeight;
        public uint DepthSrvIndex;
        public uint HiZUavIndex;
    }

    internal struct GpuInstance
    {
        public Float4 PositionAndRadius;
        public Float4 ColorAndScale;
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
        public Float4 Position;
        public Float3 Normal;
        public Float3 Color;
    }
}
