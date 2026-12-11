using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Reflective shadow map pass template: renders the light-space albedo, normal, and position of skinned and morphed meshes
/// for probe GI injection.
/// </summary>
[AibouShader(Name = "RsmCaster", HlslPath = "Hlsl/Passes/RsmCaster.hlsl", WgslPath = "Wgsl/Passes/RsmCaster.wgsl", Template = true)]
internal static partial class RsmCasterShader
{
    /// <summary>
    /// Transforms a mesh vertex into light clip space.
    /// </summary>
    /// <param name="input">The vertex attributes.</param>
    /// <returns>The RSM interpolants.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    public static RsmVSOutput RsmVS(VSInput input)
    {
        Float3 localPos = input.Position;
        if (ShaderDefines.IsDefined("AIBOU_MORPH"))
        {
            localPos = localPos + input.Normal * (drawConst.Morph0 * 0.03f);
        }

        Float4x4 skinCurr = ComputeSkinCurr(input.Bones, input.Weights, drawConst.BoneCount);
        Float4 worldPos = Mul(Mul(skinCurr, new Float4(localPos, 1.0f)), frameConst.World);
        Float3 skinNormal = Mul(skinCurr, new Float4(input.Normal, 0.0f)).xyz;
        RsmVSOutput o = default;
        o.Position = Mul(worldPos, frameConst.LightViewProj);
        o.WorldPos = worldPos.xyz;
        o.WorldNormal = Normalize(Mul(new Float4(skinNormal, 0.0f), frameConst.World).xyz);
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
            if (drawConst.EmissiveCutoff.w > 0.001f && albedo.w < drawConst.EmissiveCutoff.w)
            {
                Discard();
            }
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