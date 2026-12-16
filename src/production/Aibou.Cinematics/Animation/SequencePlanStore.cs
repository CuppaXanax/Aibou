using System.Text.Json;

namespace Aibou.Cinematics.Animation;

/// <summary>Atomically swaps validated sequence plans while existing players retain their original immutable plan.</summary>
public sealed class SequencePlanStore
{
    private SequencePlan _current;
    private long _version;

    /// <summary>Creates a store with an already prepared plan.</summary>
    public SequencePlanStore(SequencePlan initialPlan)
    {
        _current = initialPlan ?? throw new ArgumentNullException(nameof(initialPlan));
        _version = 1;
    }

    /// <summary>Gets the currently published immutable plan.</summary>
    public SequencePlan Current => Volatile.Read(ref _current);

    /// <summary>Gets the number of successfully published plans, including the initial plan.</summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>Validates a document completely before publishing its new plan.</summary>
    public bool TryReload(ReadOnlySpan<byte> utf8Json, out string? error)
    {
        try
        {
            SequenceDefinition definition = SequenceJsonSerializer.Deserialize(utf8Json);
            SequencePlan replacement = definition.Prepare();
            Volatile.Write(ref _current, replacement);
            Interlocked.Increment(ref _version);
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException or
            OverflowException or NullReferenceException or IndexOutOfRangeException or NotSupportedException)
        {
            error = exception.Message;
            return false;
        }
    }
}
