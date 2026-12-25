using Aibou.Shaders;

namespace PackagedSdkReplay.Library;

[AibouShader("LibraryGlaze")]
[ShaderAssetId("801f0cd4-9d5f-49b4-b3ab-cfa346518a34")]
[ShaderSurface("Finish", ShaderSurfaceFamily.Standard, AssetId = "788e76bd-ce97-48ad-a20d-898b32edfe35")]
public static partial class GlazeShader
{
    [SurfaceEvaluator]
    public static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues result = input;
        if (input.TexCoord.y < 0.5f)
        {
            result.BaseColor = GlazePigment.Tint(input.BaseColor, input.TexCoord);
        }
        else if (input.TexCoord.x < 0.5f)
        {
            result.Normal = new Float3(0.96f, 0f, 0.28f);
        }
        else
        {
            result.Roughness = 0.12f;
        }

        return result;
    }
}
