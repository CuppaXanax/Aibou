using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Navigation;

/// <summary>
/// Headless, zero-dependency fallback implementation of <see cref="INavigationWorld"/> for tests and environments
/// running without a navigation backend plugin. Provides direct straight-line paths and simple kinematic agent steering.
/// </summary>
public sealed class NullNavigationWorld : INavigationWorld
{
    private const int InitialAgentCapacity = 1024;
    private const int MaxObstacles = 256;
    private const int MaxAsyncRequests = 256;

    private struct AgentSlot
    {
        public bool Active;
        public Vector3 Position;
        public Vector3 Velocity;
        public Vector3 Target;
        public float MaxSpeed;
        public float Radius;
        public bool HasTarget;
    }

    private struct ObstacleSlot
    {
        public bool Active;
        public Vector3 Position;
        public float Radius;
    }

    private struct AsyncRequestSlot
    {
        public bool Active;
        public bool Completed;
        public Vector3 Start;
        public Vector3 End;
    }

    private AgentSlot[] _agents = new AgentSlot[InitialAgentCapacity];
    private readonly ObstacleSlot[] _obstacles = new ObstacleSlot[MaxObstacles];
    private readonly AsyncRequestSlot[] _requests = new AsyncRequestSlot[MaxAsyncRequests];
    private uint _nextMeshId = 1;
    private bool _hasMesh;

    /// <inheritdoc />
    public bool HasActiveNavMesh => _hasMesh;

    /// <inheritdoc />
    public int ActiveAgentCount { get; private set; }

    /// <inheritdoc />
    public int ActiveObstacleCount { get; private set; }

    /// <inheritdoc />
    public NavMeshHandle BakeNavMesh(
        in NavMeshBakeSettings settings,
        ReadOnlySpan<Vector3> vertices,
        ReadOnlySpan<int> triangleIndices,
        ReadOnlySpan<NavOffMeshLink> offMeshLinks = default)
    {
        if (vertices.IsEmpty || triangleIndices.Length < 3)
        {
            return NavMeshHandle.Invalid;
        }

        settings.Validate();
        _hasMesh = true;
        return new NavMeshHandle(_nextMeshId++);
    }

    /// <inheritdoc />
    public NavMeshHandle LoadNavMesh(ReadOnlySpan<byte> cookedBytes)
    {
        if (cookedBytes.IsEmpty)
        {
            return NavMeshHandle.Invalid;
        }

        _hasMesh = true;
        return new NavMeshHandle(_nextMeshId++);
    }

    /// <inheritdoc />
    public byte[] SerializeNavMesh(NavMeshHandle handle)
    {
        return handle.IsValid && _hasMesh ? [1] : [];
    }

    /// <inheritdoc />
    public void UnloadNavMesh(NavMeshHandle handle)
    {
        if (handle.IsValid)
        {
            _hasMesh = false;
        }
    }

    /// <inheritdoc />
    public bool SamplePosition(Vector3 position, Vector3 searchExtents, out NavPointHit hit, NavQueryFilter? filter = null)
    {
        if (!_hasMesh)
        {
            hit = default;
            return false;
        }

        hit = new NavPointHit(position, 1UL, true);
        return true;
    }

    /// <inheritdoc />
    public bool Raycast(Vector3 start, Vector3 end, out NavRaycastHit hit, NavQueryFilter? filter = null)
    {
        if (!_hasMesh)
        {
            hit = default;
            return false;
        }

        hit = new NavRaycastHit(false, 1.0f, end, Vector3.Zero);
        return true;
    }

    /// <inheritdoc />
    public NavPathStatus FindPath(
        Vector3 start,
        Vector3 end,
        Span<Vector3> waypointBuffer,
        out int waypointCount,
        NavQueryFilter? filter = null)
    {
        if (!_hasMesh || waypointBuffer.Length < 2)
        {
            waypointCount = 0;
            return NavPathStatus.Failed;
        }

        waypointBuffer[0] = start;
        waypointBuffer[1] = end;
        waypointCount = 2;
        return NavPathStatus.Complete;
    }

    /// <inheritdoc />
    public NavPathRequestHandle RequestPathAsync(Vector3 start, Vector3 end, NavQueryFilter? filter = null)
    {
        for (int i = 0; i < _requests.Length; i++)
        {
            if (!_requests[i].Active)
            {
                _requests[i] = new AsyncRequestSlot
                {
                    Active = true,
                    Completed = false,
                    Start = start,
                    End = end,
                };
                return new NavPathRequestHandle((uint)(i + 1));
            }
        }

        return NavPathRequestHandle.Invalid;
    }

    /// <inheritdoc />
    public bool TryGetAsyncPathResult(
        NavPathRequestHandle request,
        Span<Vector3> waypointBuffer,
        out int waypointCount,
        out NavPathStatus status)
    {
        int idx = (int)request.Value - 1;
        if ((uint)idx >= (uint)_requests.Length || !_requests[idx].Active)
        {
            waypointCount = 0;
            status = NavPathStatus.Invalid;
            return false;
        }

        if (!_requests[idx].Completed)
        {
            waypointCount = 0;
            status = NavPathStatus.Pending;
            return false;
        }

        Vector3 start = _requests[idx].Start;
        Vector3 end = _requests[idx].End;
        _requests[idx].Active = false;
        status = FindPath(start, end, waypointBuffer, out waypointCount);
        return true;
    }

    /// <inheritdoc />
    public NavAgentHandle AddAgent(Vector3 position, in NavAgentParams parameters)
    {
        if (ActiveAgentCount == _agents.Length)
        {
            Array.Resize(ref _agents, checked(_agents.Length * 2));
        }

        for (int i = 0; i < _agents.Length; i++)
        {
            if (!_agents[i].Active)
            {
                _agents[i] = new AgentSlot
                {
                    Active = true,
                    Position = position,
                    MaxSpeed = parameters.MaxSpeed > 0f ? parameters.MaxSpeed : NavAgentParams.Default.MaxSpeed,
                    Radius = parameters.Radius > 0f ? parameters.Radius : NavAgentParams.Default.Radius,
                };
                ActiveAgentCount++;
                return new NavAgentHandle((uint)(i + 1));
            }
        }

        return NavAgentHandle.Invalid;
    }

    /// <inheritdoc />
    public void RemoveAgent(NavAgentHandle handle)
    {
        int idx = (int)handle.Value - 1;
        if ((uint)idx < (uint)_agents.Length && _agents[idx].Active)
        {
            _agents[idx].Active = false;
            ActiveAgentCount--;
        }
    }

    /// <inheritdoc />
    public bool MoveTo(NavAgentHandle handle, Vector3 target)
    {
        int idx = (int)handle.Value - 1;
        if ((uint)idx >= (uint)_agents.Length || !_agents[idx].Active)
        {
            return false;
        }

        _agents[idx].Target = target;
        _agents[idx].HasTarget = true;
        return true;
    }

    /// <inheritdoc />
    public bool StopAgent(NavAgentHandle handle)
    {
        int idx = (int)handle.Value - 1;
        if ((uint)idx >= (uint)_agents.Length || !_agents[idx].Active)
        {
            return false;
        }

        _agents[idx].HasTarget = false;
        _agents[idx].Velocity = Vector3.Zero;
        return true;
    }

    /// <inheritdoc />
    public bool WarpAgent(NavAgentHandle handle, Vector3 position)
    {
        int idx = (int)handle.Value - 1;
        if ((uint)idx >= (uint)_agents.Length || !_agents[idx].Active)
        {
            return false;
        }

        _agents[idx].Position = position;
        _agents[idx].Velocity = Vector3.Zero;
        return true;
    }

    /// <inheritdoc />
    public bool TryGetAgentState(NavAgentHandle handle, out NavAgentState state)
    {
        int idx = (int)handle.Value - 1;
        if ((uint)idx >= (uint)_agents.Length || !_agents[idx].Active)
        {
            state = default;
            return false;
        }

        ref readonly AgentSlot slot = ref _agents[idx];
        NavAgentStatus status = slot.HasTarget ? NavAgentStatus.Moving : NavAgentStatus.Idle;
        state = new NavAgentState(slot.Position, slot.Velocity, slot.Velocity, slot.Target, status, slot.HasTarget, false);
        return true;
    }

    /// <inheritdoc />
    public NavObstacleHandle AddObstacle(Vector3 position, float radius, float height)
    {
        for (int i = 0; i < _obstacles.Length; i++)
        {
            if (!_obstacles[i].Active)
            {
                _obstacles[i] = new ObstacleSlot { Active = true, Position = position, Radius = radius };
                ActiveObstacleCount++;
                return new NavObstacleHandle((uint)(i + 1));
            }
        }

        return NavObstacleHandle.Invalid;
    }

    /// <inheritdoc />
    public void RemoveObstacle(NavObstacleHandle handle)
    {
        int idx = (int)handle.Value - 1;
        if ((uint)idx < (uint)_obstacles.Length && _obstacles[idx].Active)
        {
            _obstacles[idx].Active = false;
            ActiveObstacleCount--;
        }
    }

    /// <inheritdoc />
    public void Step(float deltaTime)
    {
        for (int i = 0; i < _requests.Length; i++)
        {
            if (_requests[i].Active)
            {
                _requests[i].Completed = true;
            }
        }

        if (deltaTime <= 0f)
        {
            return;
        }

        for (int i = 0; i < _agents.Length; i++)
        {
            ref AgentSlot agent = ref _agents[i];
            if (!agent.Active || !agent.HasTarget)
            {
                continue;
            }

            Vector3 delta = agent.Target - agent.Position;
            float dist = delta.Length();
            float stepDist = agent.MaxSpeed * deltaTime;
            if (dist <= stepDist || dist < 1e-4f)
            {
                agent.Position = agent.Target;
                agent.Velocity = Vector3.Zero;
                agent.HasTarget = false;
            }
            else
            {
                Vector3 vel = (delta / dist) * agent.MaxSpeed;
                agent.Velocity = vel;
                agent.Position += vel * deltaTime;
            }
        }
    }

    /// <inheritdoc />
    public void OnOriginShifted(Vector3 localShiftDelta, in WorldOrigin newOrigin)
    {
        for (int i = 0; i < _agents.Length; i++)
        {
            if (_agents[i].Active)
            {
                _agents[i].Position += localShiftDelta;
                _agents[i].Target += localShiftDelta;
            }
        }

        for (int i = 0; i < _obstacles.Length; i++)
        {
            if (_obstacles[i].Active)
            {
                _obstacles[i].Position += localShiftDelta;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _hasMesh = false;
        ActiveAgentCount = 0;
        ActiveObstacleCount = 0;
    }
}
