using Aibou.Shaders;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

internal static class WaterOpticsPhase
{
    internal static Float2 FromGlobalAnchor(double globalAnchorX, double globalAnchorZ)
    {
        // Promote the shader's float coefficients before multiplying by the double-precision anchor.
        double a = globalAnchorX * 0.18f + globalAnchorZ * 0.12f;
        double b = globalAnchorX * -0.11f + globalAnchorZ * 0.21f;
        return new Float2(Wrap(a), Wrap(b));
    }

    private static float Wrap(double phase)
    {
        double wrapped = phase % Math.Tau;
        return (float)(wrapped < 0 ? wrapped + Math.Tau : wrapped);
    }
}
