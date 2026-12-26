using System.Runtime.InteropServices;

namespace Aibou.Vfx;

/// <summary>
/// First four <see cref="uint"/> words of <see cref="GpuParticleEventRouter.Counters"/>
/// (<c>StructuredBuffer&lt;uint&gt;</c> debug ABI exposed in <see cref="Aibou.Rhi.RhiResourceState.ShaderResource"/> after routing).
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = 16)]
public struct GpuParticleEventCounters
{
    /// <summary>Number of bounded events accepted into the event buffer during the last routing step.</summary>
    public uint EventCount;

    /// <summary>Number of generated events discarded due to <see cref="GpuParticleEventRouter.MaxEvents"/> overflow.</summary>
    public uint DroppedEvents;

    /// <summary>Number of child particles spawned into target pools during the last routing step.</summary>
    public uint SpawnedCount;

    /// <summary>Number of child spawn requests discarded due to <see cref="GpuParticleEventRouter.MaxSpawns"/> or target pool exhaustion.</summary>
    public uint DroppedSpawns;
}
