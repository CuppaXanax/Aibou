using System.Diagnostics;
using Aibou.Core.Hosting;

namespace Aibou.Core.Diagnostics;

public readonly record struct FrameSample(
    ulong FrameIndex,
    double CpuFrameMs,
    long ManagedAllocatedBytes,
    int Gen0Delta,
    int Gen1Delta,
    int Gen2Delta);
