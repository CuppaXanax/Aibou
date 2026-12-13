using System.Diagnostics;
using Aibou.Core.Hosting;

namespace Aibou.Core.Diagnostics;

/// <summary>Represents a single captured frame profiling sample.</summary>
/// <param name="FrameIndex">The zero-based frame index.</param>
/// <param name="CpuFrameMs">The CPU frame duration in milliseconds.</param>
/// <param name="ManagedAllocatedBytes">The managed heap bytes allocated during the frame.</param>
/// <param name="Gen0Delta">The number of Gen 0 GC collections during the frame.</param>
/// <param name="Gen1Delta">The number of Gen 1 GC collections during the frame.</param>
/// <param name="Gen2Delta">The number of Gen 2 GC collections during the frame.</param>
public readonly record struct FrameSample(
    ulong FrameIndex,
    double CpuFrameMs,
    long ManagedAllocatedBytes,
    int Gen0Delta,
    int Gen1Delta,
    int Gen2Delta);
