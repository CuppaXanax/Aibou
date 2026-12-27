using Aibou.Shaders;
using Aibou.VFX;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.IntegrationTests;

[AibouGrid("TestGridAdvect")]
internal static partial class GridAdvect
{
    private static Float4 Update(Int3 cell, VFXGridFrame frame)
    {
        Float3 pos = new Float3((float)cell.x, (float)cell.y, (float)cell.z);
        Float3 vel = new Float3(frame.Control0.x, frame.Control0.y, frame.Control0.z);
        Float4 sampled = Sample(pos - vel * frame.DeltaTime);
        float pulse = Sin(frame.Time + (float)cell.x * 0.25f) * frame.Control1.x;
        return new Float4(sampled.x + pulse, sampled.y, sampled.z, sampled.w);
    }
}
