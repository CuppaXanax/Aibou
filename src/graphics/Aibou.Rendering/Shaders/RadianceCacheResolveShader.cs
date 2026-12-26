using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.Lighting.GpuRadianceCacheModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Deterministic single-writer resolve pass for the phase-separated GPU adaptive radiance cache.
/// Dispatched with one thread per cache entry (128x128 = 16,384 entries): reads the previous snapshot and
/// single-winner staged proposals, validates exact key tags against hash collisions, applies EMA accumulation
/// or age/edit eviction into the next snapshot, and resets atomic claim flags for the next frame.
/// </summary>
[AibouShader("AibouRadianceCacheResolve", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class RadianceCacheResolveShader
{
    /// <summary>Root constants for <see cref="RadianceCacheResolveShader"/>.</summary>
    internal struct ConstantsData
    {
        public uint PrevSnapshotIndex;
        public uint NextSnapshotIndex;
        public uint StagingIndex;
        public uint FrameNumber;
        public uint ClearMode;
        public uint Pad0;
        public uint Pad1;
        public uint Pad2;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ConstantsData Constants;

    [ShaderBinding(0, 1, Register = 0)]
    private static GpuRwStructuredBuffer<uint> Claims;

    [ShaderBinding(1, 0, Space = 1, BindlessIndexField = "Constants.PrevSnapshotIndex")]
    private static GpuTexture2D<Float4> PrevSnapshot;

    [ShaderBinding(1, 1, Space = 2, BindlessIndexField = "Constants.NextSnapshotIndex")]
    private static GpuRwTexture2D<Float4> NextSnapshot;

    [ShaderBinding(1, 2, Space = 1, BindlessIndexField = "Constants.StagingIndex")]
    private static GpuTexture2D<Float4> Staging;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(16, 16, 1)]
    public static void RadianceCacheResolveCS([SvDispatchThreadId] UInt3 dispatchThreadId)
    {
        uint x = dispatchThreadId.x;
        uint y = dispatchThreadId.y;
        if (x >= 128u || y >= 128u)
        {
            return;
        }

        uint entry = (y << 7) | x;
        UInt2 slot0Coord = CacheSlot0Coord(entry);
        UInt2 slot1Coord = CacheSlot1Coord(entry);
        Int3 slot0Load = new Int3((int)slot0Coord.x, (int)slot0Coord.y, 0);
        Int3 slot1Load = new Int3((int)slot1Coord.x, (int)slot1Coord.y, 0);

        uint claimed = Constants.ClearMode >= 2u ? 0u : Claims[entry];
        Claims[entry] = 0u;

        Float4 zero = new Float4(0.0f);
        Float4 prev0 = Constants.ClearMode == 0u ? PrevSnapshot.Load(slot0Load) : zero;
        Float4 prev1 = Constants.ClearMode == 0u ? PrevSnapshot.Load(slot1Load) : zero;
        float nowFrame = (float)(Constants.FrameNumber & 65535u);

        if (claimed != 0u)
        {
            Float4 prop0 = Staging.Load(slot0Load);
            Float4 prop1 = Staging.Load(slot1Load);
            if (IsCacheMetaMatch(prev0, prev1, prop1, nowFrame))
            {
                Float4 blended0 = AccumulateCacheRadiance(prev0, prop0.xyz);
                NextSnapshot.Store(slot0Coord, blended0);
                NextSnapshot.Store(slot1Coord, prop1);
            }
            else
            {
                NextSnapshot.Store(slot0Coord, new Float4(prop0.xyz, 1.0f));
                NextSnapshot.Store(slot1Coord, prop1);
            }

            return;
        }

        if (Constants.ClearMode == 0u &&
            prev0.w >= 1.0f &&
            Abs(nowFrame - prev1.w) <= MaxEntryAgeFrames)
        {
            NextSnapshot.Store(slot0Coord, prev0);
            NextSnapshot.Store(slot1Coord, prev1);
        }
        else
        {
            NextSnapshot.Store(slot0Coord, zero);
            NextSnapshot.Store(slot1Coord, zero);
        }
    }
}
