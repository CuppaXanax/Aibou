namespace Aibou.Benchmarks.GameplayGc;

// Separate, controllable pressure. The raid's own allocations are never padded to a target.
internal sealed class GameplayPressure
{
    private const int BlockKiB = 8;
    private const int KiB = 1024;
    private readonly Node[] _world;
    private readonly int _churnKiB;
    private byte[]? _transient;

    private sealed class Node
    {
        internal readonly byte[] Payload = new byte[BlockKiB * KiB];
        internal Node? Neighbor;
        internal byte[]? Recent;
    }

    internal GameplayPressure(int heapMiB, int churnKiB)
    {
        _churnKiB = churnKiB;
        _world = new Node[heapMiB * KiB / BlockKiB];
        for (int i = 0; i < _world.Length; i++)
        {
            var node = new Node();
            node.Payload.AsSpan().Fill((byte)(1 + i % 251));
            _world[i] = node;
            node.Neighbor = _world[i / 2];
        }
    }

    internal void Step(int tick)
    {
        Node? node = _world.Length == 0 ? null : _world[(uint)(tick * 7919) % _world.Length];
        if (node is not null)
        {
            node.Payload[tick % node.Payload.Length]++;
            node.Neighbor = _world[tick % _world.Length];
        }

        for (int left = _churnKiB; left > 0; left -= BlockKiB)
        {
            _transient = new byte[Math.Min(left, BlockKiB) * KiB];
            _transient[0] = (byte)tick;
            _transient[^1] = (byte)left;
        }

        if (node is not null && _churnKiB != 0)
        {
            // A small bounded fraction survives in the old graph, not the entire churn stream.
            _world[tick % Math.Min(64, _world.Length)].Recent = _transient;
        }
    }
}
