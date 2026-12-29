using Aibou.Shaders;

namespace PackagedSdkReplay.M3Library;

[ShaderModule("PackagedSdk/SurfaceReplay/M3Pigment")]
public static partial class M3PigmentModule
{
    public static Float3 Apply(
        Float3 baseColor,
        Float4 sampledPigment,
        Float4 instancePigment,
        Float3 restPosition,
        Float3 objectPosition,
        Float3 restNormal,
        Float4 custom1,
        Float4 custom2,
        Float4 custom3)
    {
        float geometry = 1.0f + 0.02f * restNormal.z +
            0.002f * (restPosition.x + objectPosition.y);
        return new Float3(
            baseColor.x * sampledPigment.x * instancePigment.x * geometry + custom1.y * 0.001f,
            baseColor.y * sampledPigment.y * instancePigment.y * geometry + custom2.z * 0.001f,
            baseColor.z * sampledPigment.z * instancePigment.z * geometry + custom3.w * 0.001f);
    }
}
