namespace Aibou.RHI.D3D12;

internal sealed class D3D12DescriptorSlots(int capacity, string name)
{
    private readonly Stack<int> _free = new(capacity);
    private int _next;

    public void EnsureAvailable(int count)
    {
        if (count > capacity - _next + _free.Count)
        {
            throw new InvalidOperationException($"D3D12 {name} descriptor heap exhausted (capacity {capacity}, requested {count}).");
        }
    }

    public int Allocate()
    {
        EnsureAvailable(1);
        if (_free.TryPop(out int slot))
        {
            return slot;
        }
        return _next++;
    }

    public void Release(int slot) => _free.Push(slot);
}
