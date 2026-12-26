namespace Aibou.Rhi.Vulkan;

// A failed submit or wait does not prove that the driver retired a readback.
// Frame fences predate the copy, so only queue/device idle can release its resources.
internal sealed class VulkanReadbackLifetime
{
    private readonly List<Action> _releases = [];

    internal bool Pending { get; private set; }

    internal void Begin()
    {
        if (Pending)
        {
            throw new InvalidOperationException("The previous Vulkan readback has not retired.");
        }
        Pending = true;
    }

    internal bool TryDefer(Action release)
    {
        if (!Pending)
        {
            return false;
        }
        _releases.Add(release);
        return true;
    }

    internal void Retire()
    {
        Pending = false;
        foreach (Action release in _releases)
        {
            release();
        }
        _releases.Clear();
    }
}
