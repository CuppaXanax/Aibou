using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

/// <summary>Runs one closest-hit hardware ray query and writes a lossless byte encoding of its result.</summary>
[AibouShader("AibouHardwareRayQuery", RequiredFeatures = ShaderFeature.RayTracing | ShaderFeature.BindlessResources)]
internal static partial class HardwareRayQueryShader
{
    internal struct ConstantsData
    {
        public Float4 OriginAndMin;
        public Float4 DirectionAndMax;
        public uint TlasSrvIndex;
        public uint ResultUavIndex;
        public uint Padding0;
        public uint Padding1;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ConstantsData Constants;

    [ShaderBinding(1, 0, Space = 9, BindlessIndexField = "Constants.TlasSrvIndex")]
    private static GpuAccelerationStructure SceneTlas;

    [ShaderBinding(1, 1, Space = 2, BindlessIndexField = "Constants.ResultUavIndex")]
    private static GpuRwTexture2D<Float4> ResultTexture;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(1, 1, 1)]
    public static void HardwareRayQueryCS([SvDispatchThreadId] UInt3 dtid)
    {
        if (dtid.x != 0u || dtid.y != 0u || dtid.z != 0u)
        {
            return;
        }

        RayQueryHit hit = TraceClosestHitRay(
            SceneTlas,
            Constants.OriginAndMin.xyz,
            Constants.DirectionAndMax.xyz,
            Constants.OriginAndMin.w,
            Constants.DirectionAndMax.w);

        WriteWord(0, hit.Hit ? AsUInt(hit.Distance) : 0u);
        WriteWord(1, hit.Hit ? hit.PrimitiveIndex : 0u);
        WriteWord(2, hit.Hit ? AsUInt(hit.Barycentrics.x) : 0u);
        WriteWord(3, hit.Hit ? AsUInt(hit.Barycentrics.y) : 0u);
        WriteWord(4, hit.Hit ? 1u : 0u);
    }

    private static void WriteWord(uint texel, uint value)
    {
        ResultTexture.Store(
            new UInt2(texel, 0u),
            new Float4(
                (float)(value & 0xFFu),
                (float)((value >> 8) & 0xFFu),
                (float)((value >> 16) & 0xFFu),
                (float)((value >> 24) & 0xFFu)));
    }
}
