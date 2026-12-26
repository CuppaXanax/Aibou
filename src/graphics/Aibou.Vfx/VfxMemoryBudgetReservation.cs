namespace Aibou.Vfx;

/// <summary>Releases a reservation created by <see cref="VfxMemoryBudget.Reserve"/>.</summary>
public sealed class VfxMemoryBudgetReservation : IDisposable
{
    private VfxMemoryBudget? _owner;
    private readonly ulong _bytes;

    internal VfxMemoryBudgetReservation(VfxMemoryBudget owner, ulong bytes)
    {
        _owner = owner;
        _bytes = bytes;
    }

    /// <inheritdoc />
    public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release(_bytes);
}
