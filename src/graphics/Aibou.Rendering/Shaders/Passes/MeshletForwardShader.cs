using System;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Direct3D 12 mesh shading pass template (shader model 6.5): an amplification shader launches one mesh shader group per
/// meshlet, and each mesh shader group emits a single colored triangle.
/// </summary>
[AibouShader(Name = "MeshletForward", Targets = ShaderTargets.Hlsl, HlslPath = "Hlsl/Passes/MeshletForward.hlsl", Template = true)]
internal static partial class MeshletForwardShader
{
    [GroupShared]
    private static MeshletPayload s_Payload;

    /// <summary>
    /// Launches one mesh shader group for the meshlet that equals the amplification group index.
    /// </summary>
    /// <param name="groupId">The amplification group index.</param>
    [ShaderEntry(ShaderStageKind.Amplification)]
    [NumThreads(1, 1, 1)]
    public static void MainAS([SvGroupId] uint groupId)
    {
        s_Payload.MeshletIndex = groupId;
        DispatchMesh(1, 1, 1, s_Payload);
    }

    /// <summary>
    /// Emits one triangle per meshlet, offset and colored by the meshlet index.
    /// </summary>
    /// <param name="tid">The thread index within the mesh shader group, one per output vertex.</param>
    /// <param name="payload">The amplification payload.</param>
    /// <param name="verts">The output vertices.</param>
    /// <param name="tris">The output triangle indices.</param>
    [ShaderEntry(ShaderStageKind.Mesh)]
    [NumThreads(3, 1, 1)]
    public static void MainMS(
        [SvGroupThreadId] uint tid,
        [MeshPayload] MeshletPayload payload,
        [MeshVertices(3)] Span<MeshletVertexOut> verts,
        [MeshIndices(1)] Span<UInt3> tris)
    {
        SetMeshOutputCounts(3, 1);
        float xOffset = payload.MeshletIndex == 0u ? -0.45f : 0.45f;
        float x = tid == 0u ? xOffset - 0.35f : (tid == 1u ? xOffset + 0.35f : xOffset);
        float y = tid == 2u ? 0.35f : -0.35f;
        Float3 position = new Float3(x, y, 0.5f);
        Float2 uv = tid == 0u ? new Float2(0.0f, 1.0f) : (tid == 1u ? new Float2(1.0f, 1.0f) : new Float2(0.5f, 0.0f));
        Float4 color = payload.MeshletIndex == 0u
            ? new Float4(0.95f, 0.15f, 0.15f, 1.0f)
            : new Float4(0.15f, 0.25f, 0.95f, 1.0f);
        MeshletVertexOut v = default;
        v.Position = new Float4(position, 1.0f);
        v.WorldPos = position;
        v.WorldNormal = new Float3(0.0f, 0.0f, -1.0f);
        v.WorldTangent = new Float4(1.0f, 0.0f, 0.0f, 1.0f);
        v.TexCoord = uv;
        v.Color = color;
        verts[(int)tid] = v;
        if (tid == 0u)
        {
            tris[0] = new UInt3(0u, 1u, 2u);
        }
    }

    /// <summary>
    /// Outputs the interpolated meshlet color.
    /// </summary>
    /// <param name="input">The mesh shader interpolants.</param>
    /// <returns>The meshlet color.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 MainPS(MeshletVertexOut input)
    {
        return input.Color;
    }

    /// <summary>The amplification-to-mesh shader payload.</summary>
    internal struct MeshletPayload
    {
        /// <summary>The index of the meshlet to emit.</summary>
        public uint MeshletIndex;
    }

    /// <summary>The vertex output of the meshlet mesh shader.</summary>
    internal struct MeshletVertexOut
    {
        /// <summary>The clip-space position.</summary>
        [SvPosition]
        public Float4 Position;

        /// <summary>The world-space position.</summary>
        public Float3 WorldPos;

        /// <summary>The world-space normal.</summary>
        public Float3 WorldNormal;

        /// <summary>The world-space tangent (xyz) and bitangent sign (w).</summary>
        public Float4 WorldTangent;

        /// <summary>The primary texture coordinate.</summary>
        public Float2 TexCoord;

        /// <summary>The vertex color.</summary>
        public Float4 Color;
    }
}