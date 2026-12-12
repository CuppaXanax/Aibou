using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Renders an extruded, front-face-culled outline hull around selected opaque meshes.
/// </summary>
[AibouShader(Name = "Outline", HlslPath = "Hlsl/Passes/Outline.hlsl", WgslPath = "Wgsl/Passes/Outline.wgsl", Template = true)]
internal static partial class OutlineShader
{
    /// <summary>
    /// Extrudes a skinned or morphed vertex along its normal.
    /// </summary>
    /// <param name="input">The source vertex.</param>
    /// <param name="vertexId">The source vertex index.</param>
    /// <returns>The outline interpolants.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    public static OutlineOutput OutlineVS(VSInput input, [SvVertexId] uint vertexId)
    {
        VSOutput vertex = EvaluateVertexFactory(input, vertexId);
        float distance = Length(vertex.WorldPos - frameConst.CameraPos.xyz);
        float width = drawConst.Npr.w * vertex.Color.w * Clamp(distance * 0.15f, 0.4f, 3.0f);
        Float3 extruded = vertex.WorldPos + vertex.WorldNormal * width;
        OutlineOutput output = default;
        output.Position = Mul(new Float4(extruded, 1.0f), frameConst.ViewProj);
        output.Ink = drawConst.ShadeColor.xyz * vertex.Color.xyz;
        return output;
    }

    /// <summary>
    /// Writes the material's ink color into the HDR target.
    /// </summary>
    /// <param name="input">The outline interpolants.</param>
    /// <returns>Opaque ink.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 OutlinePS(OutlineOutput input) => new Float4(input.Ink, 1.0f);

    /// <summary>The outline hull's clip position and ink color.</summary>
    internal struct OutlineOutput
    {
        /// <summary>The clip-space position.</summary>
        [SvPosition]
        public Float4 Position;

        /// <summary>The vertex-modulated ink color.</summary>
        public Float3 Ink;
    }
}
