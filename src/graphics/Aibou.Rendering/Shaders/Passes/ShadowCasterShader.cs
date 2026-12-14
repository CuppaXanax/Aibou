using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Shadow map depth pass template: transforms skinned and morphed meshes into light clip space and, in the
/// <c>AIBOU_ALPHA_TEST</c> permutation, discards fragments below the material alpha cutoff.
/// </summary>
[AibouShader("ShadowCaster", LogicalPath = "Passes/ShadowCaster", Template = true)]
internal static partial class ShadowCasterShader
{
    /// <summary>
    /// Transforms a mesh vertex into light clip space.
    /// </summary>
    /// <param name="input">The vertex attributes.</param>
    /// <param name="vertexId">The index into the morph delta buffer.</param>
    /// <param name="instanceId">The zero-based instance index within the draw call.</param>
    /// <returns>The shadow interpolants.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    public static ShadowVSOutput ShadowVS(VSInput input, [SvVertexId] uint vertexId, [SvInstanceId] uint instanceId)
    {
        VSOutput vertex = EvaluateVertexFactory(input, vertexId, instanceId);
        ShadowVSOutput o = default;
        o.Position = Mul(new Float4(vertex.WorldPos, 1.0f), frameConst.LightViewProj);
        o.TexCoord = input.TexCoord;
        return o;
    }

    /// <summary>
    /// Discards shadow fragments below the material alpha cutoff in the <c>AIBOU_ALPHA_TEST</c> permutation.
    /// </summary>
    /// <param name="input">The shadow interpolants.</param>
    [ShaderEntry(ShaderStageKind.Pixel)]
    public static void ShadowAlphaPS(ShadowVSOutput input)
    {
        if (ShaderDefines.IsDefined("AIBOU_ALPHA_TEST"))
        {
            float alpha = drawConst.BaseColor.w;
            if (drawConst.BaseTex != InvalidTextureIndex)
            {
                alpha *= SampleMaterialTexture(drawConst.BaseTex, input.TexCoord).w;
            }

            if (drawConst.EmissiveCutoff.w > 0.001f && alpha < drawConst.EmissiveCutoff.w)
            {
                Discard();
            }
        }
    }

    /// <summary>The interpolants of the shadow caster pass.</summary>
    internal struct ShadowVSOutput
    {
        /// <summary>The light clip-space position.</summary>
        [SvPosition]
        public Float4 Position;

        /// <summary>The primary texture coordinate.</summary>
        public Float2 TexCoord;
    }
}