using Aibou.Shaders;

namespace PackagedSdkReplay.Library;

[AibouShader("FinalLighting")]
[ShaderSurface("FinalLighting", ShaderSurfaceFamily.Standard)]
public static partial class FinalLightingShader
{
    [SurfaceEvaluator]
    public static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues result = input;
        result.BaseColor = input.VertexColor.xyz * input.TexCoord1.y;
        return result;
    }

    [SurfaceLighting]
    public static Float3 Light(SurfaceValues s, LightValues lights) =>
        s.BaseColor * (lights.LightColor * lights.Shadow + lights.AmbientIrradiance) + lights.LocalLights;
}
