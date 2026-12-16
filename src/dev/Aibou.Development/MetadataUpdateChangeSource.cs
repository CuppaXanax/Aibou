using System.Reflection.Metadata;
using Aibou.Core.Reload;
using Aibou.Development;

[assembly: MetadataUpdateHandler(typeof(MetadataUpdateChangeSource))]

namespace Aibou.Development;

/// <summary>
/// Captures .NET Hot Reload metadata update notifications thread-safely and emits <see cref="AssetKind.Code"/>
/// changes when drained on the main thread.
/// </summary>
public sealed class MetadataUpdateChangeSource : IChangeSource
{
#pragma warning disable AIBOU012 // CLR metadata notifications are process-wide; each host drains this atomic epoch independently.
    private static long s_codeEpoch;
#pragma warning restore AIBOU012
    private long _lastDrainedEpoch;

    /// <summary>
    /// Gets the monotonically incremented code hot-reload epoch updated on each metadata update notification.
    /// </summary>
    public static long CodeEpoch => Volatile.Read(ref s_codeEpoch);

    /// <summary>
    /// Initializes a new instance of <see cref="MetadataUpdateChangeSource"/> anchored at the current <see cref="CodeEpoch"/>.
    /// </summary>
    public MetadataUpdateChangeSource()
    {
        _lastDrainedEpoch = Volatile.Read(ref s_codeEpoch);
    }

    /// <summary>
    /// Invoked by the .NET runtime to clear cached type metadata during a hot-reload edit.
    /// </summary>
    /// <param name="updatedTypes">The types modified by the hot-reload delta, or <see langword="null"/> when unspecified.</param>
    public static void ClearCache(Type[]? updatedTypes)
    {
        _ = updatedTypes;
    }

    /// <summary>
    /// Invoked by the .NET runtime after a hot-reload metadata delta has been applied.
    /// Increments <see cref="CodeEpoch"/> atomically so active listeners refresh on the next frame boundary.
    /// </summary>
    /// <param name="updatedTypes">The types modified by the hot-reload delta, or <see langword="null"/> when unspecified.</param>
    public static void UpdateApplication(Type[]? updatedTypes)
    {
        _ = updatedTypes;
        Interlocked.Increment(ref s_codeEpoch);
    }

    /// <inheritdoc />
    public void DrainChanges(Action<AssetChange> onChange)
    {
        ArgumentNullException.ThrowIfNull(onChange);

        long currentEpoch = Volatile.Read(ref s_codeEpoch);
        if (currentEpoch == _lastDrainedEpoch)
        {
            return;
        }

        _lastDrainedEpoch = currentEpoch;
        uint epochId = unchecked((uint)currentEpoch);
        onChange(new AssetChange(AssetKind.Code, epochId, epochId));
    }
}
