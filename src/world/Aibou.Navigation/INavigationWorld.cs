using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Navigation;

/// <summary>
/// Backend-neutral navigation subsystem contract providing navigation mesh baking, binary loading,
/// synchronous and asynchronous pathfinding, surface queries, dynamic obstacle avoidance, and crowd simulation.
/// </summary>
public interface INavigationWorld : IWorldOriginShiftListener, IDisposable
{
    /// <summary>Gets a value indicating whether at least one navigation mesh is currently active.</summary>
    bool HasActiveNavMesh { get; }

    /// <summary>Gets the number of active crowd agents currently managed by this world.</summary>
    int ActiveAgentCount { get; }

    /// <summary>Gets the number of active dynamic obstacles currently registered in this world.</summary>
    int ActiveObstacleCount { get; }

    /// <summary>
    /// Bakes a navigation mesh from world-space triangle geometry and optional off-mesh traversal links.
    /// </summary>
    /// <param name="settings">Voxelization and polygon generation settings.</param>
    /// <param name="vertices">Triangle vertex positions in world space.</param>
    /// <param name="triangleIndices">Triangle index triples indexing into <paramref name="vertices"/>.</param>
    /// <param name="offMeshLinks">Optional off-mesh traversal links (jumps, ladders, portals).</param>
    /// <returns>A handle to the newly baked navigation mesh.</returns>
    NavMeshHandle BakeNavMesh(
        in NavMeshBakeSettings settings,
        ReadOnlySpan<Vector3> vertices,
        ReadOnlySpan<int> triangleIndices,
        ReadOnlySpan<NavOffMeshLink> offMeshLinks = default);

    /// <summary>Loads a previously serialized navigation mesh binary blob.</summary>
    /// <param name="cookedBytes">Binary data produced by <see cref="SerializeNavMesh"/>.</param>
    /// <returns>A handle to the loaded navigation mesh.</returns>
    NavMeshHandle LoadNavMesh(ReadOnlySpan<byte> cookedBytes);

    /// <summary>Serializes an active navigation mesh to a portable binary representation for offline cooking or caching.</summary>
    /// <param name="handle">Handle to the navigation mesh to serialize.</param>
    /// <returns>Cooked binary bytes that can be restored with <see cref="LoadNavMesh"/>.</returns>
    byte[] SerializeNavMesh(NavMeshHandle handle);

    /// <summary>Unloads and releases a previously baked or loaded navigation mesh.</summary>
    /// <param name="handle">Handle to unload.</param>
    void UnloadNavMesh(NavMeshHandle handle);

    /// <summary>Projects a world-space point onto the nearest walkable navigation mesh surface.</summary>
    /// <param name="position">Query position in world space.</param>
    /// <param name="searchExtents">Half-extents of the search box around <paramref name="position"/>.</param>
    /// <param name="hit">Receives the nearest surface hit when found.</param>
    /// <param name="filter">Optional traversal filter (defaults to <see cref="NavQueryFilter.Default"/>).</param>
    /// <returns><see langword="true"/> if a navigable point was found within the search extents.</returns>
    bool SamplePosition(Vector3 position, Vector3 searchExtents, out NavPointHit hit, NavQueryFilter? filter = null);

    /// <summary>Casts a ray along the walkable navigation mesh surface from <paramref name="start"/> toward <paramref name="end"/>.</summary>
    /// <param name="start">World-space ray origin.</param>
    /// <param name="end">World-space ray destination.</param>
    /// <param name="hit">Receives the raycast result.</param>
    /// <param name="filter">Optional traversal filter.</param>
    /// <returns><see langword="true"/> if the query executed against a valid start polygon.</returns>
    bool Raycast(Vector3 start, Vector3 end, out NavRaycastHit hit, NavQueryFilter? filter = null);

    /// <summary>Computes a straightened path of world-space waypoints from <paramref name="start"/> to <paramref name="end"/>.</summary>
    /// <param name="start">World-space start position.</param>
    /// <param name="end">World-space destination position.</param>
    /// <param name="waypointBuffer">Caller-supplied buffer receiving path waypoints without heap allocation.</param>
    /// <param name="waypointCount">Number of waypoints written into <paramref name="waypointBuffer"/>.</param>
    /// <param name="filter">Optional traversal filter.</param>
    /// <returns>The pathfinding outcome status.</returns>
    NavPathStatus FindPath(
        Vector3 start,
        Vector3 end,
        Span<Vector3> waypointBuffer,
        out int waypointCount,
        NavQueryFilter? filter = null);

    /// <summary>Queues an asynchronous pathfinding request evaluated during subsequent <see cref="Step"/> calls.</summary>
    /// <param name="start">World-space start position.</param>
    /// <param name="end">World-space destination position.</param>
    /// <param name="filter">Optional traversal filter.</param>
    /// <returns>A handle that can be polled via <see cref="TryGetAsyncPathResult"/>.</returns>
    NavPathRequestHandle RequestPathAsync(Vector3 start, Vector3 end, NavQueryFilter? filter = null);

    /// <summary>Attempts to retrieve and consume the result of a previously queued asynchronous path request.</summary>
    /// <param name="request">Handle returned by <see cref="RequestPathAsync"/>.</param>
    /// <param name="waypointBuffer">Caller-supplied buffer receiving the computed waypoints.</param>
    /// <param name="waypointCount">Number of waypoints written into <paramref name="waypointBuffer"/>.</param>
    /// <param name="status">Receives the current request status (<see cref="NavPathStatus.Pending"/> if not yet complete).</param>
    /// <returns><see langword="true"/> when the request has finished (succeeded or failed) and been consumed.</returns>
    bool TryGetAsyncPathResult(
        NavPathRequestHandle request,
        Span<Vector3> waypointBuffer,
        out int waypointCount,
        out NavPathStatus status);

    /// <summary>Spawns a crowd navigation agent at <paramref name="position"/>.</summary>
    /// <param name="position">Initial world-space position.</param>
    /// <param name="parameters">Agent locomotion and local-avoidance parameters.</param>
    /// <returns>A handle to the created crowd agent.</returns>
    NavAgentHandle AddAgent(Vector3 position, in NavAgentParams parameters);

    /// <summary>Removes an active crowd navigation agent.</summary>
    /// <param name="handle">Agent handle to remove.</param>
    void RemoveAgent(NavAgentHandle handle);

    /// <summary>Assigns a world-space movement destination for the specified crowd agent.</summary>
    /// <param name="handle">Agent handle.</param>
    /// <param name="target">World-space destination.</param>
    /// <returns><see langword="true"/> if the target was accepted.</returns>
    bool MoveTo(NavAgentHandle handle, Vector3 target);

    /// <summary>Cancels the current movement target of the specified crowd agent.</summary>
    /// <param name="handle">Agent handle.</param>
    /// <returns><see langword="true"/> if the agent was stopped.</returns>
    bool StopAgent(NavAgentHandle handle);

    /// <summary>Teleports a crowd agent directly to a new world-space position.</summary>
    /// <param name="handle">Agent handle.</param>
    /// <param name="position">New world-space position.</param>
    /// <returns><see langword="true"/> if the agent was relocated.</returns>
    bool WarpAgent(NavAgentHandle handle, Vector3 position);

    /// <summary>Reads the current kinematic and locomotion state of a crowd agent.</summary>
    /// <param name="handle">Agent handle.</param>
    /// <param name="state">Receives the agent state snapshot.</param>
    /// <returns><see langword="true"/> if the handle is active.</returns>
    bool TryGetAgentState(NavAgentHandle handle, out NavAgentState state);

    /// <summary>Registers a cylindrical dynamic obstacle that crowd agents steer around at runtime.</summary>
    /// <param name="position">Base center position in world space.</param>
    /// <param name="radius">Obstacle radius in meters.</param>
    /// <param name="height">Obstacle height in meters.</param>
    /// <returns>A handle to the registered obstacle.</returns>
    NavObstacleHandle AddObstacle(Vector3 position, float radius, float height);

    /// <summary>Removes a previously registered dynamic obstacle.</summary>
    /// <param name="handle">Obstacle handle to remove.</param>
    void RemoveObstacle(NavObstacleHandle handle);

    /// <summary>Advances crowd simulation, local obstacle avoidance, and queued asynchronous path requests.</summary>
    /// <param name="deltaTime">Elapsed simulation time in seconds.</param>
    void Step(float deltaTime);
}
