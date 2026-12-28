using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

[ShaderModule("Aibou/Lighting/LightLink")]
internal static partial class LightLinkModule
{
    internal static bool ReceivesLocalLight(float lightMask)
    {
        return lightMask <= 0.0f;
    }

    internal static bool LightMasksIntersect(float lightMask, uint objectIndex)
    {
        uint objectMask = objectData[objectIndex].MotionHistoryPadding0;
        if (objectMask == 0u)
        {
            return true;
        }

        uint localMask = (uint)(lightMask + 0.5f);
        return (objectMask & localMask) != 0u;
    }
}
