using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.CoverageModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>Writes linear camera-space scene depth before shaded geometry is drawn.</summary>
[AibouShader("DepthPrePass", LogicalPath = "Passes/DepthPrePass", Template = true)]
[ShaderInclude("AibouSurfaceModule", IsSystem = true)]
internal static partial class DepthPrePassShader
{
    /// <summary>Transforms a skinned or morphed vertex into camera clip space.</summary>
    /// <param name="input">The mesh vertex.</param>
    /// <param name="vertexId">The source vertex index.</param>
    /// <param name="instanceId">The zero-based instance index within the draw call.</param>
    /// <returns>Depth and alpha-test interpolants.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    public static DepthInput DepthVS(VSInput input, [SvVertexId] uint vertexId, [SvInstanceId] uint instanceId)
    {
        VSOutput vertex = EvaluateVertexFactory(input, vertexId, instanceId);
        DepthInput output = default;
        output.Position = vertex.CurrClip;
        output.WorldPos = vertex.WorldPos;
        output.TexCoord = input.TexCoord;
        return output;
    }

    /// <summary>Writes linear view depth after applying the material alpha test.</summary>
    /// <param name="input">Interpolated mesh position and UV.</param>
    /// <returns>The view-space distance along the camera forward axis.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static float DepthPS(DepthInput input)
    {
        if (ShaderDefines.IsDefined("AIBOU_ALPHA_TEST"))
        {
            ApplyBaseColorCoverageCutout(input.TexCoord);
        }
        else if (ShaderDefines.IsDefined("AIBOU_COVERAGE"))
        {
            ApplyBaseColorCoverageCutout(input.TexCoord);
        }
        return Max(Dot(input.WorldPos - frameConst.CameraPos.xyz, lightingConst.CameraForward.xyz), 0.0f);
    }

    /// <summary>Interpolated depth-only scene geometry.</summary>
    internal struct DepthInput
    {
        /// <summary>Projected position.</summary>
        [SvPosition] public Float4 Position;
        /// <summary>Unprojected world position.</summary>
        public Float3 WorldPos;
        /// <summary>Material UV for alpha-tested cutouts.</summary>
        public Float2 TexCoord;
    }
}
