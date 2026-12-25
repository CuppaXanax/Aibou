using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.CoverageModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Reflective shadow map pass template: renders the light-space albedo, normal, and position of skinned and morphed meshes
/// for probe GI injection.
/// </summary>
[AibouShader("RsmCaster", LogicalPath = "Passes/RsmCaster", Template = true)]
[ShaderInclude("AibouSurfaceModule", IsSystem = true)]
internal static partial class RsmCasterShader
{
    /// <summary>
    /// Transforms a mesh vertex into light clip space.
    /// </summary>
    /// <param name="input">The vertex attributes.</param>
    /// <param name="vertexId">The index into the morph delta buffer.</param>
    /// <param name="instanceId">The zero-based instance index within the draw call.</param>
    /// <returns>The RSM interpolants.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    public static RsmVSOutput RsmVS(VSInput input, [SvVertexId] uint vertexId, [SvInstanceId] uint instanceId)
    {
        VSOutput vertex = EvaluateVertexFactory(input, vertexId, instanceId);
        RsmVSOutput o = default;
        o.Position = Mul(new Float4(vertex.WorldPos, 1.0f), frameConst.LightViewProj);
        o.WorldPos = vertex.WorldPos;
        o.WorldNormal = vertex.WorldNormal;
        o.TexCoord = input.TexCoord;
        return o;
    }

    /// <summary>
    /// Writes the linear albedo, encoded normal, and world position of an RSM texel.
    /// </summary>
    /// <param name="input">The RSM interpolants.</param>
    /// <returns>The three RSM render target outputs.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    public static RsmPSOutput RsmPS(RsmVSOutput input)
    {
        Float4 albedo = drawConst.BaseColor;
        if (drawConst.BaseTex != InvalidTextureIndex)
        {
            Float4 texSample = SampleMaterialTexture(drawConst.BaseTex, input.TexCoord);
            albedo = new Float4(albedo.xyz * Pow(Max(texSample.xyz, new Float3(0.0f)), new Float3(2.2f)), albedo.w * texSample.w);
        }

        if (ShaderDefines.IsDefined("AIBOU_ALPHA_TEST"))
        {
            albedo.w = ApplyCoverageCutout(input.TexCoord, albedo.w);
        }
        else if (ShaderDefines.IsDefined("AIBOU_COVERAGE"))
        {
            albedo.w = ApplyCoverageCutout(input.TexCoord, albedo.w);
        }

        RsmPSOutput o = default;
        o.Albedo = new Float4(Saturate(albedo.xyz), 1.0f);
        o.Normal = new Float4(Normalize(input.WorldNormal) * 0.5f + 0.5f, 1.0f);
        o.Position = new Float4(input.WorldPos, 1.0f);
        return o;
    }

    /// <summary>The render target outputs of the reflective shadow map pass.</summary>
    internal struct RsmPSOutput
    {
        /// <summary>The linear albedo.</summary>
        [SvTarget(0)]
        public Float4 Albedo;

        /// <summary>The world-space normal encoded to [0, 1].</summary>
        [SvTarget(1)]
        public Float4 Normal;

        /// <summary>The world-space position (xyz) and coverage (w).</summary>
        [SvTarget(2)]
        public Float4 Position;
    }
}