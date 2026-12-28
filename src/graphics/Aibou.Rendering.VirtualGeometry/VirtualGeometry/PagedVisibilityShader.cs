#pragma warning disable AIBOU084 // Fixed shader bindings form the contract between this built-in visibility pass and its root constants.
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.VirtualGeometry;

[AibouShader("AibouPagedVisibility", RequiredFeatures = ShaderFeature.BindlessResources)]
[ShaderProgram("Raster", ShaderProgramKind.Graphics, nameof(PageVS), nameof(PagePS))]
[ShaderProgram("Resolve", ShaderProgramKind.Graphics, nameof(ShadeVS), nameof(ShadePS))]
internal static partial class PagedVisibilityShader
{
    internal struct Parameters
    {
        public Float4 X;
        public Float4 Y;
        public Float4 Z;
        public Float4 W;
        public uint Geometry;
        public uint Visibility;
        public uint Mode;
        public uint FirstCornerOrTriangleLimit;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static Parameters Constants;

    [ShaderBinding(1, 0, Space = 4, BindlessIndexField = "Constants.Geometry")]
    private static GpuStructuredBuffer<Float4> Data;

    [ShaderBinding(1, 1, Space = 1, BindlessIndexField = "Constants.Visibility")]
    private static GpuTexture2D<Float4> Visibility;

    internal struct Vertex
    {
        [SvPosition]
        public Float4 Position;
        public Float4 Payload;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static Vertex PageVS([SvVertexId] uint vertexId)
    {
        Vertex result;
        uint id = vertexId + Constants.FirstCornerOrTriangleLimit;
        Float4 p = new Float4(Data[id * 2u].xyz, 1.0f);
        result.Position = new Float4(Dot(p, Constants.X), Dot(p, Constants.Y), Dot(p, Constants.Z), Dot(p, Constants.W));
        // Two exact 11-bit integers fit in RG16F. Zero denotes an uncovered pixel.
        uint triangle = id / 3u + 1u;
        uint corner = id % 3u;
        result.Payload = new Float4((float)(triangle & 2047u), (float)(triangle >> 11),
            corner == 0u ? 1.0f : 0.0f, corner == 1u ? 1.0f : 0.0f);
        return result;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 PagePS(Vertex input) => input.Payload;

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static Vertex ShadeVS([SvVertexId] uint id)
    {
        Vertex result;
        Float2 uv = new Float2((id << 1) & 2u, id & 2u);
        result.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        result.Payload = new Float4(0.0f);
        return result;
    }

    private static Float3 Tint(float value)
    {
        uint rgb = (uint)value;
        return new Float3((float)(rgb & 255u), (float)((rgb >> 8) & 255u), (float)((rgb >> 16) & 255u)) / 255.0f;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 ShadePS(Vertex input)
    {
        Float4 hit = Visibility.Load(new Int3((int)input.Position.x, (int)input.Position.y, 0));
        uint triangle = (uint)(hit.x + 0.5f) + ((uint)(hit.y + 0.5f) << 11);
        if (triangle == 0u || triangle > Constants.FirstCornerOrTriangleLimit)
        {
            return new Float4(0.08f, 0.12f, 0.20f, 1.0f);
        }
        uint offset = (triangle - 1u) * 6u;
        Float3 w = new Float3(hit.z, hit.w, Max(0.0f, 1.0f - hit.z - hit.w));
        Float4 a = Data[offset + 1u];
        Float4 b = Data[offset + 3u];
        Float4 c = Data[offset + 5u];
        Float3 n = Normalize(a.xyz * w.x + b.xyz * w.y + c.xyz * w.z + new Float3(0.0f, 1e-6f, 0.0f));
        Float3 albedo = Tint(a.w) * w.x + Tint(b.w) * w.y + Tint(c.w) * w.z;
        float shadow = Data[offset].w * w.x + Data[offset + 2u].w * w.y + Data[offset + 4u].w * w.z;
        float sun = Saturate(Dot(n, Normalize(new Float3(0.55f, 0.78f, 0.30f))));
        if (Constants.Mode == 2u)
        {
            return new Float4(new Float3(0.96f, 0.44f, 0.12f) * (0.35f + 0.65f * sun), 1.0f);
        }
        return new Float4(Saturate(albedo * (0.3f + 0.9f * sun * shadow)), 1.0f);
    }
}
