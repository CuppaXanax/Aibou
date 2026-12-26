using Aibou.Shaders;
using Aibou.Vfx;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.IntegrationTests;

[AibouVfx("TestSparkBirth")]
internal static partial class SparkBirth
{
    private static VfxPoint Update(VfxPoint p, VfxFrame frame, uint slot)
    {
        if (p.Alive != 0u || slot == frame.Seed)
        {
            return p;
        }
        float t = (float)slot / (float)frame.Count;
        float angle = t * 18.849556f + frame.Time;
        float radius = 0.12f + t * 0.68f;
        p.Position = new Float3(Cos(angle) * radius, Sin(angle) * radius, 0.5f);
        p.Rotation = angle + 1.5707963f;
        p.Color = new Float4(t, 0.8f - t * 0.6f, 1.0f, 1.0f);
        p.Size = 7.0f + t * 4.0f;
        p.Alive = 1u;
        p.Lifetime = 2.0f;
        return p;
    }
}
