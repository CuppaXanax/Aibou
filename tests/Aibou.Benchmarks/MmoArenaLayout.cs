using System.Numerics;

namespace Aibou.Benchmarks;

/// <summary>Shared world geometry and protocol ID ranges, not live server state.</summary>
internal sealed class MmoArenaLayout
{
    internal const float Radius = 32;
    private readonly Vector3[] _centers;
    internal bool IsShard { get; }
    internal bool IsIsland { get; }
    internal bool LargeWorld => IsShard || IsIsland;
    internal int Players { get; }
    internal int LocalCapacity => IsIsland ? 28 : Math.Min(Players, 100);
    internal int FirstCrystal => Players * 3;
    internal int FirstDrone => IsIsland ? 600 : IsShard ? Players * 4 : 800;
    internal int ActiveEntities => IsIsland ? 1000 : IsShard ? Players * 5 : 1024;
    internal int Entities => ActiveEntities + (IsIsland ? MmoIsland.PropCount : 0);
    // Destroyed network slots survive until all interested clients acknowledge the destroy.
    internal int NetCapacity => Entities + (IsIsland ? 1024 : 0);
    internal int ScopeCapacity => IsShard ? 512 : 1024;
    internal int TickRate { get; }
    internal int SnapshotPeriod => IsIsland ? 1 : 3;
    internal double Dt => 1.0 / TickRate;
    internal float Interest => IsIsland ? 42 : IsShard ? 26 : 14;
    internal float HalfExtent => LargeWorld ? 800 : Radius;
    internal int RadarPeriod => LargeWorld ? TickRate / 2 : 6;
    internal int RadarBits => LargeWorld ? 12 : 10;
    internal Vector3 Center(int player) => _centers[player];

    internal MmoArenaLayout(int? shardPlayers, bool island = false, bool sixtyHz = false)
    {
        IsShard = shardPlayers.HasValue;
        IsIsland = island;
        TickRate = IsShard || island && !sixtyHz ? 30 : 60;
        Players = shardPlayers ?? 100;
        _centers = new Vector3[Players];
        if (island)
        {
            for (int i = LocalCapacity; i < Players; i++)
            {
                int district = (i - LocalCapacity) / 8;
                float angle = district * MathF.Tau / 9;
                _centers[i] = (390 + district % 3 * 115) * new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle));
            }
            return;
        }
        // The central battle has up to 100 players. Satellite battles fill a
        // golden-angle spiral, leaving a clear gap around the central arena.
        const int regionalPlayers = 25;
        int regions = (Players - LocalCapacity + regionalPlayers - 1) / regionalPlayers;
        for (int i = LocalCapacity; i < Players; i++)
        {
            int region = (i - LocalCapacity) / regionalPlayers;
            float angle = region * 2.399963f;
            float distance = 745 * MathF.Sqrt(.22f + .78f * (region + 1) / regions);
            _centers[i] = distance * new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle));
        }
    }

    internal Vector3 Formation(int i, float t)
    {
        int squad = i / 5, member = i % 5;
        bool central = LargeWorld && i < LocalCapacity;
        float r = central ? 4 + 3.2f * (squad % 4) : 6 + 5.5f * (squad % 4);
        float phase = IsShard && central ? MathF.Tau * ((squad / 4) * .2f + (squad % 4) * .05f) : squad * 2.399963f;
        float theta = phase + t * (squad % 2 == 0 ? 3.1f : -3.1f) / r;
        float offset = member == 0 ? 0 : IsShard && !central ? 4.8f : 1.6f;
        return Center(i) + new Vector3(r * MathF.Sin(theta) + offset * MathF.Sin(member * MathF.PI / 2), 0,
            r * MathF.Cos(theta) + offset * MathF.Cos(member * MathF.PI / 2));
    }
}
