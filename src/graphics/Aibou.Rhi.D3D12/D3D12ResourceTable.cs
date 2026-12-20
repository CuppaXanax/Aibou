namespace Aibou.Rhi.D3D12;

internal sealed class D3D12ResourceTable<T>(int initialCapacity) where T : struct
{
    private T[] _entries = new T[initialCapacity];
    private readonly Stack<uint> _free = new(initialCapacity);

    // Zero is the invalid handle. Reuse slots only after their GPU fence retires.
    public uint HandleLimit { get; private set; } = 1;
    public ref T this[uint handle] => ref _entries[handle];

    public uint Allocate()
    {
        if (_free.TryPop(out uint slot))
        {
            return slot;
        }
        if (HandleLimit == _entries.Length)
        {
            Array.Resize(ref _entries, checked(_entries.Length * 2));
        }
        return HandleLimit++;
    }

    public void Release(uint handle) => _free.Push(handle);
}
