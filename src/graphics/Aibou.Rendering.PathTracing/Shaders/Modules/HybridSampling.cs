using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathRandom;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

[ShaderModule("Aibou/HybridSampling")]
internal static partial class HybridSampling
{
    internal static bool RefreshReceiver(uint index, uint frame, uint period, float samples, float motion, float error)
    {
        if (samples < 2.0f || motion > 1.0f || error > 0.25f)
        {
            return true;
        }
        uint cadence = samples >= 8.0f && error < 0.05f ? period : Max(1u, period / 2u);
        return ((Mix(index) + frame) & (cadence - 1u)) == 0u;
    }

    // Streaming reservoir: light id, sum of weights, represented samples, selected target.
    internal static Float4 UpdateReservoir(Float4 state, uint light, float target, float proposalWeight, float count, float draw)
    {
        float weight = target * proposalWeight * count;
        float total = state.y + weight;
        bool replace = draw * total < weight;
        return new Float4(replace ? (float)light : state.x, total, state.z + count, replace ? target : state.w);
    }

    internal static float ReservoirWeight(Float4 state) =>
        state.w > 0.0f ? state.y / Max(1e-10f, state.z * state.w) : 0.0f;

    internal static Float3 DiffuseDirection(Float3 normal, float u, float v)
    {
        Float3 axis = Abs(normal.z) > 0.95f ? new Float3(1.0f, 0.0f, 0.0f) : new Float3(0.0f, 0.0f, 1.0f);
        Float3 tangent = Normalize(Cross(axis, normal));
        float angle = 6.2831853f * v;
        return normal * Sqrt(1.0f - u) + Sqrt(u) * (Cos(angle) * tangent + Sin(angle) * Cross(normal, tangent));
    }
}
