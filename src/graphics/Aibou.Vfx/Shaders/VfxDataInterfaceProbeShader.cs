using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

[AibouShader("AibouVfxDataInterfaceProbe")]
internal static partial class VfxDataInterfaceProbeShader
{
    internal struct MeshVertex
    {
        public Float3 Position;
        public Float3 Normal;
    }

    [ConstantBuffer, ShaderBinding(0, 0)]
    internal static VfxFrame Frame;

    [ShaderBinding(0, 1)]
    internal static GpuRwStructuredBuffer<VfxPoint> Particles;

    [ConstantBuffer, ShaderBinding(0, 2)]
    internal static VfxGrid3DInfo GridInfo;

    [ConstantBuffer, ShaderBinding(0, 3, Register = 1)]
    internal static VfxMeshInfo MeshInfo;

    [ShaderBinding(1, 0)]
    internal static GpuStructuredBuffer<Float4> Grid;

    [ShaderBinding(1, 1)]
    internal static GpuTexture2D<Float4> ColorTexture;

    [ShaderBinding(1, 2, SampleType = ShaderBindingSampleType.Depth)]
    internal static GpuDepthTexture2D SceneDepth;

    [ShaderBinding(1, 3)]
    internal static GpuStructuredBuffer<MeshVertex> MeshVertices;

    [ShaderBinding(1, 4)]
    internal static GpuStructuredBuffer<uint> MeshIndices;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    internal static void SampleCS([SvDispatchThreadId] UInt3 id)
    {
        uint slot = id.x;
        if (slot >= Frame.Count)
        {
            return;
        }

        VfxPoint particle = Particles[slot];
        if (particle.Alive == 0u)
        {
            return;
        }
        Float3 gridPosition = (particle.Position - GridInfo.OriginSpacing.xyz) / GridInfo.OriginSpacing.w;
        Float4 field = SampleGrid(gridPosition);
        uint vertexIndex = MeshIndices[slot % MeshInfo.Counts.y];
        MeshVertex vertex = MeshVertices[vertexIndex];
        Float4 color = ColorTexture.Load(new Int3(0, 0, 0));
        float depth = SceneDepth.Load(new Int3(0, 0, 0));

        particle.Position = field.xyz;
        particle.Velocity = new Float3(field.w, vertex.Position.x, vertex.Normal.y);
        particle.Color = color;
        particle.Size = depth;
        particle.Rotation = vertex.Position.z;
        Particles[slot] = particle;
    }

    private static Float4 SampleGrid(Float3 p)
    {
        UInt3 dimensions = GridInfo.Dimensions.xyz;
        Float3 maxPosition = new Float3((float)(dimensions.x - 1u), (float)(dimensions.y - 1u), (float)(dimensions.z - 1u));
        p = Clamp(p, new Float3(0.0f), maxPosition);
        uint x = (uint)Floor(p.x);
        uint y = (uint)Floor(p.y);
        uint z = (uint)Floor(p.z);
        uint x1 = Min(x + 1u, dimensions.x - 1u);
        uint y1 = Min(y + 1u, dimensions.y - 1u);
        uint z1 = Min(z + 1u, dimensions.z - 1u);
        float u = p.x - (float)x;
        float v = p.y - (float)y;
        float w = p.z - (float)z;
        Float4 a = Lerp(LoadGrid(x, y, z), LoadGrid(x1, y, z), u);
        Float4 b = Lerp(LoadGrid(x, y1, z), LoadGrid(x1, y1, z), u);
        Float4 c = Lerp(LoadGrid(x, y, z1), LoadGrid(x1, y, z1), u);
        Float4 d = Lerp(LoadGrid(x, y1, z1), LoadGrid(x1, y1, z1), u);
        return Lerp(Lerp(a, b, v), Lerp(c, d, v), w);
    }

    private static Float4 LoadGrid(uint x, uint y, uint z)
    {
        uint index = (z * GridInfo.Dimensions.y + y) * GridInfo.Dimensions.x + x;
        return Grid[index];
    }

    private static Float4 Lerp(Float4 a, Float4 b, float t) => a + (b - a) * t;
}
