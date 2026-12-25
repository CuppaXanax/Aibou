using Aibou.Shaders;

namespace PackagedSdkReplay.Library;

[ShaderModule]
internal static class GlazePigment
{
    public static Float3 Tint(Float3 color, Float2 uv) =>
        color * (uv.x < 0.5f ? new Float3(1f, 0.03f, 0.03f) : new Float3(0.03f, 0.03f, 1f));
}
