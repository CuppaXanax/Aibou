using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Navigation;
using Aibou.Plugin.DotRecast;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class NavigationTests
{
    [Fact]
    public void BakeRejectsInvalidSettingsRatherThanChangingTheRequestedMesh()
    {
        using var nav = new DotRecastNavigationWorld();
        var (vertices, indices) = BuildArenaWithCentralWall();
        var defaults = NavMeshBakeSettings.Default;
        foreach (var settings in new[]
        {
            defaults with { MaxVertsPerPoly = 7 },
            defaults with { CellSize = float.NaN },
            defaults with { CellHeight = -1f },
            defaults with { AgentMaxSlopeDegrees = 90f },
            defaults with { AgentRadius = float.PositiveInfinity }
        })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => nav.BakeNavMesh(settings, vertices, indices));
        }

        Assert.False(nav.HasActiveNavMesh);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AgentStorageGrowsPastOriginalLimitAndReusesRemovedSlots(bool useRecast)
    {
        using INavigationWorld nav = useRecast ? new DotRecastNavigationWorld() : new NullNavigationWorld();
        var (verts, indices) = BuildArenaWithCentralWall();
        Assert.True(nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices).IsValid);
        const int originalCapacity = 1024;
        var position = new Vector3(-6f, 0f, 9f);
        var first = nav.AddAgent(position, NavAgentParams.Default);
        Assert.True(first.IsValid);
        for (int i = 0; i < originalCapacity; i++)
        {
            Assert.True(nav.AddAgent(position, NavAgentParams.Default).IsValid);
        }

        nav.RemoveAgent(first);
        Assert.Equal(originalCapacity, nav.ActiveAgentCount);
        Assert.Equal(first, nav.AddAgent(position, NavAgentParams.Default));
    }

    private static (Vector3[] Verts, int[] Indices) BuildArenaWithCentralWall()
    {
        var verts = new List<Vector3>();
        var indices = new List<int>();

        // 24m x 24m flat floor at Y = 0 (CCW winding facing +Y)
        AddBox(verts, indices, new Vector3(-12f, -0.5f, -12f), new Vector3(12f, 0f, 12f));

        // Central wall spanning X in [-1, 1], Z in [-6, 6], height 4m (leaves 6m gaps on Z > 6 and Z < -6)
        AddBox(verts, indices, new Vector3(-1f, 0f, -6f), new Vector3(1f, 4f, 6f));

        return (verts.ToArray(), indices.ToArray());
    }

    private static (Vector3[] Verts, int[] Indices) BuildTwoPlatformsSeparatedByGap()
    {
        var verts = new List<Vector3>();
        var indices = new List<int>();

        // Left platform: X in [-10, -2], Z in [-5, 5], Y = 0
        AddBox(verts, indices, new Vector3(-10f, -0.5f, -5f), new Vector3(-2f, 0f, 5f));
        // Right platform: X in [2, 10], Z in [-5, 5], Y = 0 (4m gap across X in [-2, 2])
        AddBox(verts, indices, new Vector3(2f, -0.5f, -5f), new Vector3(10f, 0f, 5f));

        return (verts.ToArray(), indices.ToArray());
    }

    private static void AddBox(List<Vector3> verts, List<int> indices, Vector3 min, Vector3 max)
    {
        int b = verts.Count;
        verts.Add(new Vector3(min.X, min.Y, min.Z)); // 0
        verts.Add(new Vector3(max.X, min.Y, min.Z)); // 1
        verts.Add(new Vector3(max.X, max.Y, min.Z)); // 2
        verts.Add(new Vector3(min.X, max.Y, min.Z)); // 3
        verts.Add(new Vector3(min.X, min.Y, max.Z)); // 4
        verts.Add(new Vector3(max.X, min.Y, max.Z)); // 5
        verts.Add(new Vector3(max.X, max.Y, max.Z)); // 6
        verts.Add(new Vector3(min.X, max.Y, max.Z)); // 7

        // Top (+Y) - CCW looking from +Y (Recast expects upward-facing normals)
        indices.AddRange([b + 3, b + 7, b + 6, b + 3, b + 6, b + 2]);
        // Bottom (-Y)
        indices.AddRange([b + 0, b + 1, b + 5, b + 0, b + 5, b + 4]);
        // Front (+Z)
        indices.AddRange([b + 4, b + 5, b + 6, b + 4, b + 6, b + 7]);
        // Back (-Z)
        indices.AddRange([b + 1, b + 0, b + 3, b + 1, b + 3, b + 2]);
        // Right (+X)
        indices.AddRange([b + 5, b + 1, b + 2, b + 5, b + 2, b + 6]);
        // Left (-X)
        indices.AddRange([b + 0, b + 4, b + 7, b + 0, b + 7, b + 3]);
    }

    [Fact]
    public void PluginRegistersDotRecastNavigationWorld()
    {
        using var host = AibouHostBuilder.Create()
            .UseDotRecastNavigation()
            .Build();
        host.Start();

        var nav = host.Services.GetRequiredService<INavigationWorld>();
        Assert.IsType<DotRecastNavigationWorld>(nav);
        Assert.False(nav.HasActiveNavMesh);
    }

    [Fact]
    public void BakeNavMeshFindsPathAroundCentralWallAndRaycastDetectsObstacle()
    {
        using var nav = new DotRecastNavigationWorld();
        (Vector3[] verts, int[] indices) = BuildArenaWithCentralWall();

        NavMeshHandle mesh = nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices);
        Assert.True(mesh.IsValid);
        Assert.True(nav.HasActiveNavMesh);

        // Sample a point on the left side
        Assert.True(nav.SamplePosition(new Vector3(-6f, 0.5f, 0f), new Vector3(2f, 4f, 2f), out NavPointHit hit));
        Assert.True(hit.IsValid);
        Assert.InRange(hit.Position.Y, -0.5f, 0.5f);

        // Raycast directly through the central wall must hit before t = 1
        Assert.True(nav.Raycast(new Vector3(-6f, 0f, 0f), new Vector3(6f, 0f, 0f), out NavRaycastHit wallHit));
        Assert.True(wallHit.Hit);
        Assert.InRange(wallHit.Fraction, 0.05f, 0.9f);

        // Raycast along open corridor (Z = 9) must be unobstructed
        Assert.True(nav.Raycast(new Vector3(-6f, 0f, 9f), new Vector3(6f, 0f, 9f), out NavRaycastHit openHit));
        Assert.False(openHit.Hit);
        Assert.Equal(1.0f, openHit.Fraction, 3);

        // Path from (-6, 0, 0) to (6, 0, 0) must detour around the wall (|Z| > 5.5 on at least one waypoint)
        Span<Vector3> waypoints = stackalloc Vector3[64];
        NavPathStatus status = nav.FindPath(new Vector3(-6f, 0f, 0f), new Vector3(6f, 0f, 0f), waypoints, out int count);
        Assert.Equal(NavPathStatus.Complete, status);
        Assert.True(count >= 3, $"Expected detour path with >= 3 waypoints, got {count}");

        bool detouredAroundWall = false;
        for (int i = 0; i < count; i++)
        {
            if (MathF.Abs(waypoints[i].Z) > 5.5f)
            {
                detouredAroundWall = true;
                break;
            }
        }
        Assert.True(detouredAroundWall, "Expected path to route around the central wall at |Z| > 5.5.");
    }

    [Fact]
    public void OffMeshLinkBridgesDisconnectedPlatforms()
    {
        using var nav = new DotRecastNavigationWorld();
        (Vector3[] verts, int[] indices) = BuildTwoPlatformsSeparatedByGap();

        // First without off-mesh link: path across gap cannot complete
        NavMeshHandle disconnected = nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices);
        Assert.True(disconnected.IsValid);

        Span<Vector3> waypoints = stackalloc Vector3[32];
        NavPathStatus noLinkStatus = nav.FindPath(new Vector3(-6f, 0f, 0f), new Vector3(6f, 0f, 0f), waypoints, out _);
        Assert.NotEqual(NavPathStatus.Complete, noLinkStatus);

        // Now bake with a bidirectional jump/bridge off-mesh link
        NavOffMeshLink[] links =
        [
            new NavOffMeshLink(new Vector3(-3f, 0f, 0f), new Vector3(3f, 0f, 0f), Radius: 1.0f, Bidirectional: true),
        ];
        NavMeshHandle bridged = nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices, links);
        Assert.True(bridged.IsValid);

        NavPathStatus bridgedStatus = nav.FindPath(new Vector3(-6f, 0f, 0f), new Vector3(6f, 0f, 0f), waypoints, out int count);
        Assert.Equal(NavPathStatus.Complete, bridgedStatus);
        Assert.True(count >= 2);
        Assert.True(Vector3.Distance(waypoints[count - 1], new Vector3(6f, 0f, 0f)) < 1.0f);
    }

    [Fact]
    public void BinarySerializationRoundTripsNavMesh()
    {
        using var nav = new DotRecastNavigationWorld();
        (Vector3[] verts, int[] indices) = BuildArenaWithCentralWall();

        NavMeshHandle baked = nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices);
        byte[] cooked = nav.SerializeNavMesh(baked);
        Assert.NotEmpty(cooked);

        nav.UnloadNavMesh(baked);
        Assert.False(nav.HasActiveNavMesh);

        NavMeshHandle loaded = nav.LoadNavMesh(cooked);
        Assert.True(loaded.IsValid);
        Assert.True(nav.HasActiveNavMesh);

        Span<Vector3> waypoints = stackalloc Vector3[64];
        NavPathStatus status = nav.FindPath(new Vector3(-6f, 0f, 0f), new Vector3(6f, 0f, 0f), waypoints, out int count);
        Assert.Equal(NavPathStatus.Complete, status);
        Assert.True(count >= 3);
    }

    [Fact]
    public void AsyncPathRequestResolvesOnStep()
    {
        using var nav = new DotRecastNavigationWorld();
        (Vector3[] verts, int[] indices) = BuildArenaWithCentralWall();
        nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices);

        NavPathRequestHandle req = nav.RequestPathAsync(new Vector3(-6f, 0f, 0f), new Vector3(6f, 0f, 0f));
        Assert.True(req.IsValid);

        Span<Vector3> waypoints = stackalloc Vector3[64];
        Assert.False(nav.TryGetAsyncPathResult(req, waypoints, out _, out NavPathStatus pendingStatus));
        Assert.Equal(NavPathStatus.Pending, pendingStatus);

        nav.Step(1f / 60f);

        Assert.True(nav.TryGetAsyncPathResult(req, waypoints, out int count, out NavPathStatus doneStatus));
        Assert.Equal(NavPathStatus.Complete, doneStatus);
        Assert.True(count >= 3);
    }

    [Fact]
    public void CrowdAgentsNavigateAroundDynamicObstaclesAndEachOther()
    {
        using var nav = new DotRecastNavigationWorld();
        (Vector3[] verts, int[] indices) = BuildArenaWithCentralWall();
        nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices);

        NavAgentParams agentParams = NavAgentParams.Default with { MaxSpeed = 5.0f, MaxAcceleration = 12.0f };
        NavAgentHandle a = nav.AddAgent(new Vector3(-8f, 0f, 9f), agentParams);
        NavAgentHandle b = nav.AddAgent(new Vector3(8f, 0f, 9f), agentParams);
        Assert.Equal(2, nav.ActiveAgentCount);

        NavObstacleHandle obstacle = nav.AddObstacle(new Vector3(0f, 0f, 9f), radius: 1.0f, height: 2.0f);
        Assert.True(obstacle.IsValid);
        Assert.Equal(1, nav.ActiveObstacleCount);

        Assert.True(nav.MoveTo(a, new Vector3(8f, 0f, 9f)));
        Assert.True(nav.MoveTo(b, new Vector3(-8f, 0f, 9f)));

        float minPairDist = float.MaxValue;
        for (int step = 0; step < 300; step++)
        {
            nav.Step(1f / 30f);
            Assert.True(nav.TryGetAgentState(a, out NavAgentState sa));
            Assert.True(nav.TryGetAgentState(b, out NavAgentState sb));
            minPairDist = MathF.Min(minPairDist, Vector3.Distance(sa.Position, sb.Position));
        }

        Assert.True(nav.TryGetAgentState(a, out NavAgentState finalA));
        Assert.True(nav.TryGetAgentState(b, out NavAgentState finalB));

        Assert.True(Vector3.Distance(finalA.Position, new Vector3(8f, 0f, 9f)) < 2.0f, $"Agent A ended at {finalA.Position}");
        Assert.True(Vector3.Distance(finalB.Position, new Vector3(-8f, 0f, 9f)) < 2.0f, $"Agent B ended at {finalB.Position}");
        Assert.True(minPairDist > 0.5f, $"Agents overlapped during head-on pass (min dist = {minPairDist:F2}m)");

        nav.RemoveObstacle(obstacle);
        nav.RemoveAgent(a);
        nav.RemoveAgent(b);
        Assert.Equal(0, nav.ActiveObstacleCount);
        Assert.Equal(0, nav.ActiveAgentCount);
    }

    [Fact]
    public void FloatingOriginShiftPreservesNavigationAccuracyInO1()
    {
        using var nav = new DotRecastNavigationWorld();
        (Vector3[] verts, int[] indices) = BuildArenaWithCentralWall();
        nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices);

        var shift = new Vector3(-5000f, 0f, 3000f);
        nav.OnOriginShifted(shift, new WorldOrigin(5000.0, 0.0, -3000.0));

        Vector3 shiftedStart = new Vector3(-6f, 0f, 0f) + shift;
        Vector3 shiftedEnd = new Vector3(6f, 0f, 0f) + shift;

        Assert.True(nav.SamplePosition(shiftedStart, new Vector3(2f, 4f, 2f), out NavPointHit hit));
        Assert.True(Vector3.Distance(hit.Position, shiftedStart) < 1.0f);

        Span<Vector3> waypoints = stackalloc Vector3[64];
        NavPathStatus status = nav.FindPath(shiftedStart, shiftedEnd, waypoints, out int count);
        Assert.Equal(NavPathStatus.Complete, status);
        Assert.True(count >= 3);
        Assert.True(Vector3.Distance(waypoints[count - 1], shiftedEnd) < 1.0f);
    }

    [Fact]
    public void EcsNavAgentSystemSyncsAgentPositionAndFacingToEntityTransform()
    {
        using var nav = new DotRecastNavigationWorld();
        (Vector3[] verts, int[] indices) = BuildArenaWithCentralWall();
        nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices);

        using var world = new EntityWorld();
        var system = new NavAgentSystem(nav);

        Entity npc = world.Spawn();
        npc.Position = new Vector3(-8f, 0f, 9f);
        NavAgentHandle handle = npc.AddNavAgent(nav, NavAgentParams.Default with { MaxSpeed = 6.0f });
        Assert.True(handle.IsValid);
        Assert.True(npc.MoveTo(nav, new Vector3(8f, 0f, 9f)));

        for (int i = 0; i < 90; i++)
        {
            system.Execute(world, 1f / 30f);
        }

        Assert.True(npc.Position.X > 4.0f, $"Expected NPC to advance toward X=8, ended at {npc.Position}");
    }

    [Fact]
    public void SteadyStateQueriesAllocateZeroBytes()
    {
        using var nav = new DotRecastNavigationWorld();
        (Vector3[] verts, int[] indices) = BuildArenaWithCentralWall();
        nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices);

        Span<Vector3> waypoints = stackalloc Vector3[64];
        var start = new Vector3(-6f, 0f, 0f);
        var end = new Vector3(6f, 0f, 0f);
        var extents = new Vector3(2f, 4f, 2f);

        // Warm up JIT & internal caches
        for (int i = 0; i < 10; i++)
        {
            nav.SamplePosition(start, extents, out _);
            nav.Raycast(start, end, out _);
            nav.FindPath(start, end, waypoints, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
        {
            nav.SamplePosition(start, extents, out _);
            nav.Raycast(start, end, out _);
            nav.FindPath(start, end, waypoints, out _);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void NullNavigationWorldProvidesStandaloneFallback()
    {
        using var nav = new NullNavigationWorld();
        Vector3[] verts = [Vector3.Zero, Vector3.UnitX, Vector3.UnitZ];
        int[] indices = [0, 1, 2];

        NavMeshHandle mesh = nav.BakeNavMesh(NavMeshBakeSettings.Default, verts, indices);
        Assert.True(mesh.IsValid);

        NavAgentHandle agent = nav.AddAgent(Vector3.Zero, NavAgentParams.Default with { MaxSpeed = 10f });
        Assert.True(nav.MoveTo(agent, new Vector3(5f, 0f, 0f)));
        nav.Step(0.5f);

        Assert.True(nav.TryGetAgentState(agent, out NavAgentState state));
        Assert.True(Vector3.Distance(state.Position, new Vector3(5f, 0f, 0f)) < 0.01f);
    }
}
