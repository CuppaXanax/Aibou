namespace Aibou.VFX;

/// <summary>Releases a reservation created by <see cref="VFXMemoryBudget.Reserve"/>.</summary>
public sealed class VFXMemoryBudgetReservation : IDisposable
{
    private VFXMemoryBudget? _owner;
    private readonly ulong _bytes;

    internal VFXMemoryBudgetReservation(VFXMemoryBudget owner, ulong bytes)
    {
        _owner = owner;
        _bytes = bytes;
    }

    /// <inheritdoc />
    public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release(_bytes);
}
