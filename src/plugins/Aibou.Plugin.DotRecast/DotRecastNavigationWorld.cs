using System.Numerics;
using Aibou.Core.Math;
using Aibou.Navigation;
using DotRecast.Core;
using DotRecast.Core.Numerics;
using DotRecast.Detour;
using DotRecast.Detour.Crowd;
using DotRecast.Detour.Io;
using DotRecast.Recast;
using DotRecast.Recast.Geom;

namespace Aibou.Plugin.DotRecast;

/// <summary>
/// Production <see cref="INavigationWorld"/> backend powered by DotRecast (Recast NavMesh baking, Detour pathfinding,
/// off-mesh links, binary serialization, crowd local avoidance, dynamic obstacles, and O(1) floating-origin support).
/// </summary>
public sealed class DotRecastNavigationWorld : INavigationWorld
{
    private const int MaxPolys = 256;
    private const int MaxStraightPath = 256;
    private const int InitialAgentCapacity = 1024;
    private const int MaxObstacles = 256;
    private const int MaxAsyncRequests = 256;
    private const int DefaultWalkableFlag = 1;
    private const int DefaultMaxVertsPerPoly = 6;
    private const float MaxCrowdAgentRadius = 4.0f;

    private static readonly RcVec3f DefaultQueryExtents = new(2.0f, 4.0f, 2.0f);

    private struct AsyncRequestSlot
    {
        public bool Active;
        public bool Completed;
        public Vector3 Start;
        public Vector3 End;
        public NavQueryFilter? Filter;
        public NavPathStatus Status;
        public int WaypointCount;
        public Vector3[] Waypoints;
    }

    private DtCrowdAgent?[] _agentSlots = new DtCrowdAgent?[InitialAgentCapacity];
    private readonly DtCrowdAgent?[] _obstacleSlots = new DtCrowdAgent?[MaxObstacles];
    private readonly AsyncRequestSlot[] _asyncRequests = new AsyncRequestSlot[MaxAsyncRequests];

    // Pre-allocated scratch buffers so steady-state queries allocate 0 B.
    private readonly long[] _polyScratch = new long[MaxPolys];
    private readonly DtStraightPath[] _straightPathScratch = new DtStraightPath[MaxStraightPath];
    private readonly DtQueryDefaultFilter _defaultFilter = new(ushort.MaxValue, 0, CreateUnitAreaCosts());
    private readonly float[] _customFilterCosts;
    private readonly DtQueryDefaultFilter _customFilterScratch;

    private DtNavMesh? _navMesh;
    private DtNavMeshQuery? _query;
    private DtCrowd? _crowd;
    private uint _activeMeshId;
    private uint _nextMeshId = 1;
    private Vector3 _originOffset;

    /// <summary>Initializes a new <see cref="DotRecastNavigationWorld"/>.</summary>
    public DotRecastNavigationWorld()
    {
        _customFilterCosts = CreateUnitAreaCosts();
        _customFilterScratch = new DtQueryDefaultFilter(ushort.MaxValue, 0, _customFilterCosts);
        for (int i = 0; i < _asyncRequests.Length; i++)
        {
            _asyncRequests[i].Waypoints = new Vector3[MaxStraightPath];
        }
    }

    /// <inheritdoc />
    public bool HasActiveNavMesh => _navMesh != null;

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
        if (vertices.IsEmpty || triangleIndices.Length < 3 || (triangleIndices.Length % 3) != 0)
        {
            return NavMeshHandle.Invalid;
        }

        settings.Validate();
        NavMeshBakeSettings resolved = settings == default ? NavMeshBakeSettings.Default : settings;

        float[] flatVerts = new float[vertices.Length * 3];
        Vector3 min = vertices[0] - _originOffset;
        Vector3 max = min;

        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 v = vertices[i] - _originOffset;
            flatVerts[i * 3 + 0] = v.X;
            flatVerts[i * 3 + 1] = v.Y;
            flatVerts[i * 3 + 2] = v.Z;
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }

        int[] faces = triangleIndices.ToArray();
        var geom = new RcSampleInputGeomProvider(flatVerts, faces);

        int maxVertsPerPoly = resolved.MaxVertsPerPoly;
        var walkableAreaMod = new RcAreaModification(1);

        var cfg = new RcConfig(
            RcPartition.WATERSHED,
            resolved.CellSize,
            resolved.CellHeight,
            resolved.AgentMaxSlopeDegrees,
            resolved.AgentHeight,
            resolved.AgentRadius,
            resolved.AgentMaxClimb,
            resolved.RegionMinArea,
            resolved.RegionMergeArea,
            resolved.EdgeMaxLength,
            resolved.EdgeMaxError,
            maxVertsPerPoly,
            resolved.DetailSampleDist,
            resolved.DetailSampleMaxError,
            filterLowHangingObstacles: true,
            filterLedgeSpans: true,
            filterWalkableLowHeightSpans: true,
            walkableAreaMod,
            buildMeshDetail: true);

        var bmin = new RcVec3f(min.X, min.Y, min.Z);
        var bmax = new RcVec3f(max.X, max.Y, max.Z);
        var builderCfg = new RcBuilderConfig(cfg, bmin, bmax);
        var builder = new RcBuilder();
        RcBuilderResult result = builder.Build(geom, builderCfg, keepInterResults: false);

        RcPolyMesh? pmesh = result.Mesh;
        RcPolyMeshDetail? dmesh = result.MeshDetail;
        if (pmesh == null || pmesh.npolys <= 0)
        {
            return NavMeshHandle.Invalid;
        }

        for (int i = 0; i < pmesh.npolys; i++)
        {
            if (pmesh.areas[i] != 0)
            {
                pmesh.flags[i] = DefaultWalkableFlag;
            }
        }

        var createParams = new DtNavMeshCreateParams
        {
            verts = pmesh.verts,
            vertCount = pmesh.nverts,
            polys = pmesh.polys,
            polyAreas = pmesh.areas,
            polyFlags = pmesh.flags,
            polyCount = pmesh.npolys,
            nvp = pmesh.nvp,
            detailMeshes = dmesh?.meshes,
            detailVerts = dmesh?.verts,
            detailVertsCount = dmesh?.nverts ?? 0,
            detailTris = dmesh?.tris,
            detailTriCount = dmesh?.ntris ?? 0,
            walkableHeight = resolved.AgentHeight,
            walkableRadius = resolved.AgentRadius,
            walkableClimb = resolved.AgentMaxClimb,
            bmin = pmesh.bmin,
            bmax = pmesh.bmax,
            cs = cfg.Cs,
            ch = cfg.Ch,
            buildBvTree = true,
        };

        if (!offMeshLinks.IsEmpty)
        {
            int count = offMeshLinks.Length;
            float[] conVerts = new float[count * 6];
            float[] conRad = new float[count];
            int[] conFlags = new int[count];
            int[] conAreas = new int[count];
            int[] conDir = new int[count];
            int[] conUserId = new int[count];

            for (int i = 0; i < count; i++)
            {
                NavOffMeshLink link = offMeshLinks[i];
                Vector3 s = link.Start - _originOffset;
                Vector3 e = link.End - _originOffset;
                conVerts[i * 6 + 0] = s.X;
                conVerts[i * 6 + 1] = s.Y;
                conVerts[i * 6 + 2] = s.Z;
                conVerts[i * 6 + 3] = e.X;
                conVerts[i * 6 + 4] = e.Y;
                conVerts[i * 6 + 5] = e.Z;
                conRad[i] = link.Radius > 0f ? link.Radius : settings.AgentRadius;
                conFlags[i] = link.Flags == 0 ? DefaultWalkableFlag : link.Flags;
                conAreas[i] = link.AreaId == 0 ? 1 : link.AreaId;
                conDir[i] = link.Bidirectional ? 1 : 0;
                conUserId[i] = link.UserId;
            }

            createParams.offMeshConVerts = conVerts;
            createParams.offMeshConRad = conRad;
            createParams.offMeshConFlags = conFlags;
            createParams.offMeshConAreas = conAreas;
            createParams.offMeshConDir = conDir;
            createParams.offMeshConUserID = conUserId;
            createParams.offMeshConCount = count;
        }

        DtMeshData meshData = DtNavMeshBuilder.CreateNavMeshData(createParams);
        var navMesh = new DtNavMesh();
        DtStatus status = navMesh.Init(meshData, maxVertsPerPoly, 0);
        if (status.Failed())
        {
            return NavMeshHandle.Invalid;
        }

        return ActivateNavMesh(navMesh);
    }

    /// <inheritdoc />
    public NavMeshHandle LoadNavMesh(ReadOnlySpan<byte> cookedBytes)
    {
        if (cookedBytes.IsEmpty)
        {
            return NavMeshHandle.Invalid;
        }

        using var ms = new MemoryStream(cookedBytes.ToArray(), writable: false);
        using var br = new BinaryReader(ms);
        var reader = new DtMeshSetReader();
        DtNavMesh? navMesh = reader.Read(br, DefaultMaxVertsPerPoly);
        if (navMesh == null)
        {
            return NavMeshHandle.Invalid;
        }

        return ActivateNavMesh(navMesh);
    }

    /// <inheritdoc />
    public byte[] SerializeNavMesh(NavMeshHandle handle)
    {
        if (!handle.IsValid || handle.Value != _activeMeshId || _navMesh == null)
        {
            return [];
        }

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        var writer = new DtMeshSetWriter();
        writer.Write(bw, _navMesh, RcByteOrder.LITTLE_ENDIAN, cCompatibility: false);
        bw.Flush();
        return ms.ToArray();
    }

    /// <inheritdoc />
    public void UnloadNavMesh(NavMeshHandle handle)
    {
        if (!handle.IsValid || handle.Value != _activeMeshId)
        {
            return;
        }

        ResetRuntimeState();
    }

    /// <inheritdoc />
    public bool SamplePosition(Vector3 position, Vector3 searchExtents, out NavPointHit hit, NavQueryFilter? filter = null)
    {
        if (_query == null)
        {
            hit = default;
            return false;
        }

        IDtQueryFilter dtFilter = ResolveFilter(filter);
        RcVec3f center = ToNav(position);
        RcVec3f extents = new(searchExtents.X, searchExtents.Y, searchExtents.Z);

        DtStatus status = _query.FindNearestPoly(center, extents, dtFilter, out long polyRef, out RcVec3f nearestPt, out _);
        if (status.Failed() || polyRef == 0)
        {
            hit = default;
            return false;
        }

        hit = new NavPointHit(FromNav(nearestPt), unchecked((ulong)polyRef), true);
        return true;
    }

    /// <inheritdoc />
    public bool Raycast(Vector3 start, Vector3 end, out NavRaycastHit hit, NavQueryFilter? filter = null)
    {
        if (_query == null)
        {
            hit = default;
            return false;
        }

        IDtQueryFilter dtFilter = ResolveFilter(filter);
        RcVec3f navStart = ToNav(start);
        RcVec3f navEnd = ToNav(end);

        DtStatus findStart = _query.FindNearestPoly(navStart, DefaultQueryExtents, dtFilter, out long startRef, out RcVec3f clampedStart, out _);
        if (findStart.Failed() || startRef == 0)
        {
            hit = default;
            return false;
        }

        DtStatus rayStatus = _query.Raycast(
            startRef,
            clampedStart,
            navEnd,
            dtFilter,
            out float t,
            out RcVec3f hitNormal,
            _polyScratch,
            out _,
            _polyScratch.Length);

        if (rayStatus.Failed())
        {
            hit = default;
            return false;
        }

        bool didHit = t < 1.0f;
        float clampedT = didHit ? Math.Clamp(t, 0f, 1f) : 1.0f;
        Vector3 worldStart = FromNav(clampedStart);
        Vector3 worldEnd = end;
        Vector3 hitPoint = Vector3.Lerp(worldStart, worldEnd, clampedT);
        Vector3 normal = didHit ? new Vector3(hitNormal.X, hitNormal.Y, hitNormal.Z) : Vector3.Zero;
        hit = new NavRaycastHit(didHit, clampedT, hitPoint, normal);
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
        waypointCount = 0;
        if (_query == null || waypointBuffer.IsEmpty)
        {
            return NavPathStatus.Failed;
        }

        IDtQueryFilter dtFilter = ResolveFilter(filter);
        RcVec3f navStart = ToNav(start);
        RcVec3f navEnd = ToNav(end);

        DtStatus startStatus = _query.FindNearestPoly(navStart, DefaultQueryExtents, dtFilter, out long startRef, out RcVec3f startPt, out _);
        DtStatus endStatus = _query.FindNearestPoly(navEnd, DefaultQueryExtents, dtFilter, out long endRef, out RcVec3f endPt, out _);

        if (startStatus.Failed() || endStatus.Failed() || startRef == 0 || endRef == 0)
        {
            return NavPathStatus.Failed;
        }

        DtStatus pathStatus = _query.FindPath(
            startRef,
            endRef,
            startPt,
            endPt,
            dtFilter,
            _polyScratch,
            out int polyCount,
            _polyScratch.Length);

        if (pathStatus.Failed() || polyCount <= 0)
        {
            return NavPathStatus.Failed;
        }

        bool isPartial = pathStatus.IsPartial() || _polyScratch[polyCount - 1] != endRef;

        RcVec3f actualEnd = endPt;
        if (isPartial)
        {
            _query.ClosestPointOnPoly(_polyScratch[polyCount - 1], endPt, out actualEnd, out _);
        }

        int maxOut = Math.Min(waypointBuffer.Length, _straightPathScratch.Length);
        DtStatus straightStatus = _query.FindStraightPath(
            startPt,
            actualEnd,
            _polyScratch,
            polyCount,
            _straightPathScratch,
            out int straightCount,
            maxOut,
            0);

        if (straightStatus.Failed() || straightCount <= 0)
        {
            return NavPathStatus.Failed;
        }

        for (int i = 0; i < straightCount; i++)
        {
            waypointBuffer[i] = FromNav(_straightPathScratch[i].pos);
        }

        waypointCount = straightCount;
        return isPartial ? NavPathStatus.Partial : NavPathStatus.Complete;
    }

    /// <inheritdoc />
    public NavPathRequestHandle RequestPathAsync(Vector3 start, Vector3 end, NavQueryFilter? filter = null)
    {
        for (int i = 0; i < _asyncRequests.Length; i++)
        {
            if (!_asyncRequests[i].Active)
            {
                _asyncRequests[i].Active = true;
                _asyncRequests[i].Completed = false;
                _asyncRequests[i].Start = start;
                _asyncRequests[i].End = end;
                _asyncRequests[i].Filter = filter;
                _asyncRequests[i].Status = NavPathStatus.Pending;
                _asyncRequests[i].WaypointCount = 0;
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
        if ((uint)idx >= (uint)_asyncRequests.Length || !_asyncRequests[idx].Active)
        {
            waypointCount = 0;
            status = NavPathStatus.Invalid;
            return false;
        }

        ref AsyncRequestSlot slot = ref _asyncRequests[idx];
        if (!slot.Completed)
        {
            waypointCount = 0;
            status = NavPathStatus.Pending;
            return false;
        }

        int copyCount = Math.Min(slot.WaypointCount, waypointBuffer.Length);
        slot.Waypoints.AsSpan(0, copyCount).CopyTo(waypointBuffer);
        waypointCount = copyCount;
        status = slot.Status;
        slot.Active = false;
        slot.Filter = null;
        return true;
    }

    /// <inheritdoc />
    public NavAgentHandle AddAgent(Vector3 position, in NavAgentParams parameters)
    {
        if (_crowd == null)
        {
            return NavAgentHandle.Invalid;
        }

        int freeSlot = -1;
        for (int i = 0; i < _agentSlots.Length; i++)
        {
            if (_agentSlots[i] == null)
            {
                freeSlot = i;
                break;
            }
        }

        if (freeSlot < 0)
        {
            freeSlot = _agentSlots.Length;
            Array.Resize(ref _agentSlots, checked(freeSlot * 2));
        }

        var defaults = NavAgentParams.Default;
        var agentParams = new DtCrowdAgentParams
        {
            radius = parameters.Radius > 0f ? parameters.Radius : defaults.Radius,
            height = parameters.Height > 0f ? parameters.Height : defaults.Height,
            maxAcceleration = parameters.MaxAcceleration > 0f ? parameters.MaxAcceleration : defaults.MaxAcceleration,
            maxSpeed = parameters.MaxSpeed > 0f ? parameters.MaxSpeed : defaults.MaxSpeed,
            collisionQueryRange = parameters.CollisionQueryRange > 0f ? parameters.CollisionQueryRange : defaults.CollisionQueryRange,
            pathOptimizationRange = parameters.PathOptimizationRange > 0f ? parameters.PathOptimizationRange : defaults.PathOptimizationRange,
            separationWeight = parameters.SeparationWeight,
            obstacleAvoidanceType = Math.Clamp((int)parameters.AvoidanceQuality, 0, 3),
            queryFilterType = 0,
            updateFlags = DtCrowdAgentUpdateFlags.DT_CROWD_ANTICIPATE_TURNS
                | DtCrowdAgentUpdateFlags.DT_CROWD_OPTIMIZE_VIS
                | DtCrowdAgentUpdateFlags.DT_CROWD_OPTIMIZE_TOPO
                | DtCrowdAgentUpdateFlags.DT_CROWD_OBSTACLE_AVOIDANCE
                | DtCrowdAgentUpdateFlags.DT_CROWD_SEPARATION,
        };

        DtCrowdAgent? agent = _crowd.AddAgent(ToNav(position), agentParams);
        if (agent == null)
        {
            return NavAgentHandle.Invalid;
        }

        _agentSlots[freeSlot] = agent;
        ActiveAgentCount++;
        return new NavAgentHandle((uint)(freeSlot + 1));
    }

    /// <inheritdoc />
    public void RemoveAgent(NavAgentHandle handle)
    {
        int idx = (int)handle.Value - 1;
        if ((uint)idx >= (uint)_agentSlots.Length)
        {
            return;
        }

        DtCrowdAgent? agent = _agentSlots[idx];
        if (agent == null)
        {
            return;
        }

        _crowd?.RemoveAgent(agent);
        _agentSlots[idx] = null;
        ActiveAgentCount--;
    }

    /// <inheritdoc />
    public bool MoveTo(NavAgentHandle handle, Vector3 target)
    {
        if (_crowd == null || _query == null)
        {
            return false;
        }

        int idx = (int)handle.Value - 1;
        if ((uint)idx >= (uint)_agentSlots.Length)
        {
            return false;
        }

        DtCrowdAgent? agent = _agentSlots[idx];
        if (agent is null)
        {
            return false;
        }

        RcVec3f navTarget = ToNav(target);
        DtStatus status = _query.FindNearestPoly(navTarget, DefaultQueryExtents, _defaultFilter, out long targetRef, out RcVec3f clampedTarget, out _);
        if (status.Failed() || targetRef == 0)
        {
            return false;
        }

        return _crowd.RequestMoveTarget(agent, targetRef, clampedTarget);
    }

    /// <inheritdoc />
    public bool StopAgent(NavAgentHandle handle)
    {
        if (_crowd == null)
        {
            return false;
        }

        int idx = (int)handle.Value - 1;
        if ((uint)idx >= (uint)_agentSlots.Length)
        {
            return false;
        }

        DtCrowdAgent? agent = _agentSlots[idx];
        return agent is not null && _crowd.ResetMoveTarget(agent);
    }

    /// <inheritdoc />
    public bool WarpAgent(NavAgentHandle handle, Vector3 position)
    {
        if (_crowd == null)
        {
            return false;
        }

        int idx = (int)handle.Value - 1;
        if ((uint)idx >= (uint)_agentSlots.Length)
        {
            return false;
        }

        DtCrowdAgent? oldAgent = _agentSlots[idx];
        if (oldAgent is null)
        {
            return false;
        }

        DtCrowdAgentParams savedParams = oldAgent.option;
        _crowd.RemoveAgent(oldAgent);

        DtCrowdAgent? warped = _crowd.AddAgent(ToNav(position), savedParams);
        if (warped == null)
        {
            _agentSlots[idx] = null;
            ActiveAgentCount--;
            return false;
        }

        _agentSlots[idx] = warped;
        return true;
    }

    /// <inheritdoc />
    public bool TryGetAgentState(NavAgentHandle handle, out NavAgentState state)
    {
        int idx = (int)handle.Value - 1;
        if ((uint)idx >= (uint)_agentSlots.Length)
        {
            state = default;
            return false;
        }

        DtCrowdAgent? agent = _agentSlots[idx];
        if (agent is null)
        {
            state = default;
            return false;
        }
        bool isOffMesh = agent.state == DtCrowdAgentState.DT_CROWDAGENT_STATE_OFFMESH;
        bool hasTarget = agent.targetState is DtMoveRequestState.DT_CROWDAGENT_TARGET_VALID
            or DtMoveRequestState.DT_CROWDAGENT_TARGET_REQUESTING
            or DtMoveRequestState.DT_CROWDAGENT_TARGET_WAITING_FOR_QUEUE
            or DtMoveRequestState.DT_CROWDAGENT_TARGET_WAITING_FOR_PATH
            or DtMoveRequestState.DT_CROWDAGENT_TARGET_VELOCITY;

        NavAgentStatus status;
        if (agent.state == DtCrowdAgentState.DT_CROWDAGENT_STATE_INVALID)
        {
            status = NavAgentStatus.Invalid;
        }
        else if (isOffMesh)
        {
            status = NavAgentStatus.OffMeshLink;
        }
        else if (agent.targetState == DtMoveRequestState.DT_CROWDAGENT_TARGET_FAILED)
        {
            status = NavAgentStatus.Blocked;
        }
        else if (hasTarget && agent.vel.LengthSquared() > 1e-4f)
        {
            status = NavAgentStatus.Moving;
        }
        else
        {
            status = NavAgentStatus.Idle;
        }

        state = new NavAgentState(
            FromNav(agent.npos),
            new Vector3(agent.vel.X, agent.vel.Y, agent.vel.Z),
            new Vector3(agent.dvel.X, agent.dvel.Y, agent.dvel.Z),
            FromNav(agent.targetPos),
            status,
            hasTarget,
            isOffMesh);
        return true;
    }

    /// <inheritdoc />
    public NavObstacleHandle AddObstacle(Vector3 position, float radius, float height)
    {
        if (_crowd == null || radius <= 0f)
        {
            return NavObstacleHandle.Invalid;
        }

        int freeSlot = -1;
        for (int i = 0; i < _obstacleSlots.Length; i++)
        {
            if (_obstacleSlots[i] == null)
            {
                freeSlot = i;
                break;
            }
        }

        if (freeSlot < 0)
        {
            return NavObstacleHandle.Invalid;
        }

        // Model runtime dynamic obstacles as zero-speed crowd blockers so moving agents steer around them via local avoidance.
        var obstacleParams = new DtCrowdAgentParams
        {
            radius = Math.Min(radius, MaxCrowdAgentRadius),
            height = height > 0f ? height : 2.0f,
            maxAcceleration = 0f,
            maxSpeed = 0f,
            collisionQueryRange = radius * 2f,
            pathOptimizationRange = 0f,
            separationWeight = 0f,
            obstacleAvoidanceType = 0,
            queryFilterType = 0,
            updateFlags = 0,
        };

        DtCrowdAgent? blocker = _crowd.AddAgent(ToNav(position), obstacleParams);
        if (blocker == null)
        {
            return NavObstacleHandle.Invalid;
        }

        _obstacleSlots[freeSlot] = blocker;
        ActiveObstacleCount++;
        return new NavObstacleHandle((uint)(freeSlot + 1));
    }

    /// <inheritdoc />
    public void RemoveObstacle(NavObstacleHandle handle)
    {
        int idx = (int)handle.Value - 1;
        if ((uint)idx >= (uint)_obstacleSlots.Length)
        {
            return;
        }

        DtCrowdAgent? blocker = _obstacleSlots[idx];
        if (blocker == null)
        {
            return;
        }

        _crowd?.RemoveAgent(blocker);
        _obstacleSlots[idx] = null;
        ActiveObstacleCount--;
    }

    /// <inheritdoc />
    public void Step(float deltaTime)
    {
        // Process queued async path requests in bounded batches without heap allocations.
        for (int i = 0; i < _asyncRequests.Length; i++)
        {
            ref AsyncRequestSlot req = ref _asyncRequests[i];
            if (!req.Active || req.Completed)
            {
                continue;
            }

            req.Status = FindPath(req.Start, req.End, req.Waypoints, out req.WaypointCount, req.Filter);
            req.Completed = true;
        }

        if (_crowd != null && deltaTime > 0f)
        {
            _crowd.Update(deltaTime, null);
        }
    }

    /// <inheritdoc />
    public void OnOriginShifted(Vector3 localShiftDelta, in WorldOrigin newOrigin)
    {
        _originOffset += localShiftDelta;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ResetRuntimeState();
    }

    private NavMeshHandle ActivateNavMesh(DtNavMesh navMesh)
    {
        ResetRuntimeState();
        _navMesh = navMesh;
        _query = new DtNavMeshQuery(navMesh);

        var crowdConfig = new DtCrowdConfig(MaxCrowdAgentRadius);
        _crowd = new DtCrowd(crowdConfig, navMesh, _ => new DtQueryDefaultFilter(ushort.MaxValue, 0, CreateUnitAreaCosts()));

        _activeMeshId = _nextMeshId++;
        return new NavMeshHandle(_activeMeshId);
    }

    private void ResetRuntimeState()
    {
        Array.Clear(_agentSlots);
        Array.Clear(_obstacleSlots);
        for (int i = 0; i < _asyncRequests.Length; i++)
        {
            _asyncRequests[i].Active = false;
            _asyncRequests[i].Completed = false;
            _asyncRequests[i].Filter = null;
        }

        ActiveAgentCount = 0;
        ActiveObstacleCount = 0;
        _crowd = null;
        _query = null;
        _navMesh = null;
        _activeMeshId = 0;
    }

    private DtQueryDefaultFilter ResolveFilter(NavQueryFilter? filter)
    {
        if (filter == null || ReferenceEquals(filter, NavQueryFilter.Default))
        {
            return _defaultFilter;
        }

        _customFilterScratch.SetIncludeFlags(filter.IncludeFlags);
        _customFilterScratch.SetExcludeFlags(filter.ExcludeFlags);
        ReadOnlySpan<float> costs = filter.AreaCosts;
        for (int i = 0; i < costs.Length && i < _customFilterCosts.Length; i++)
        {
            _customFilterCosts[i] = costs[i];
        }

        return _customFilterScratch;
    }

    private RcVec3f ToNav(Vector3 worldPos)
    {
        Vector3 local = worldPos - _originOffset;
        return new RcVec3f(local.X, local.Y, local.Z);
    }

    private Vector3 FromNav(RcVec3f navPos)
    {
        return new Vector3(navPos.X, navPos.Y, navPos.Z) + _originOffset;
    }

    private static float[] CreateUnitAreaCosts()
    {
        float[] costs = new float[NavQueryFilter.MaxAreas];
        Array.Fill(costs, 1.0f);
        return costs;
    }
}
