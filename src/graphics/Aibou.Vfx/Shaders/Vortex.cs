using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

[AibouVfx("AibouVortex")]
internal static partial class Vortex
{
    private static VfxPoint Update(VfxPoint p, VfxFrame frame, uint slot)
    {
        if (p.Alive == 0u)
        {
            return p;
        }
        p.Age = p.Age + frame.DeltaTime;
        if (p.Age >= p.Lifetime)
        {
            p.Alive = 0u;
            return p;
        }
        Float3 offset = frame.Control0.xyz - p.Position;
        Float3 tangent = new Float3(-offset.y, offset.x, 0.0f);
        Float3 force = offset * frame.Control0.w + tangent * frame.Control1.x;
        p.Velocity = (p.Velocity + force * frame.DeltaTime) * Max(0.0f, 1.0f - frame.Control1.y * frame.DeltaTime);
        p.Position = p.Position + p.Velocity * frame.DeltaTime;
        p.Rotation = p.Rotation + p.AngularVelocity * frame.DeltaTime;
        p.Color.w = Saturate(1.0f - p.Age / p.Lifetime);
        return p;
    }
}
