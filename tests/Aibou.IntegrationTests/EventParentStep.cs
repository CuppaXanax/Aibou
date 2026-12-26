using Aibou.Shaders;
using Aibou.Vfx;

namespace Aibou.IntegrationTests;

[AibouVfx("TestEventParentStep")]
internal static partial class EventParentStep
{
    // Control0.x = birthSlotCount, Control0.y = gravityY, Control0.z = floorY, Control0.w = bounceRestitution
    private static VfxPoint Update(VfxPoint p, VfxFrame frame, uint slot)
    {
        if (p.Alive == 0u)
        {
            if (slot < (uint)frame.Control0.x)
            {
                p.Position = new Float3((float)slot, 2.0f, 0.0f);
                p.Velocity = new Float3(1.0f, 0.0f, 0.0f);
                p.Age = 0.0f;
                p.Lifetime = 1.0f;
                p.Color = new Float4(1.0f, 1.0f, 1.0f, 1.0f);
                p.Size = 4.0f;
                p.Alive = 1u;
            }
            return p;
        }

        p.Age = p.Age + frame.DeltaTime;
        if (p.Age >= p.Lifetime)
        {
            p.Alive = 0u;
            return p;
        }

        p.Velocity = new Float3(p.Velocity.x, p.Velocity.y + frame.Control0.y * frame.DeltaTime, p.Velocity.z);
        p.Position = p.Position + p.Velocity * frame.DeltaTime;
        if (p.Position.y < frame.Control0.z)
        {
            p.Position = new Float3(p.Position.x, frame.Control0.z, p.Position.z);
            if (p.Velocity.y < 0.0f)
            {
                p.Velocity = new Float3(p.Velocity.x, -p.Velocity.y * frame.Control0.w, p.Velocity.z);
            }
        }
        return p;
    }
}
