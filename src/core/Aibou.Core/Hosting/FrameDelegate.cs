using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>Callback invoked by the host with frame timing and index information.</summary>
public delegate void FrameDelegate(FrameContext context);
