using System.Numerics;

namespace Aibou.Networking;

/// <summary>
/// Server-side query-based lag compensator storing a fixed ring buffer of per-entity bounding spheres/capsules across historical ticks.
/// Performs exact ray-sphere and ray-capsule intersection against interpolated historical hitboxes without ever mutating live ECS or physics worlds, with zero steady-state allocations.
/// </summary>
public sealed class LagCompensator
{
    private readonly int _mask;
    private readonly NetTick[] _frameTicks;
    private readonly int[] _frameCounts;
    private readonly bool[] _frameValid;
    private readonly HitboxSnapshot[] _hitboxes;

    /// <summary>
    /// Initializes a new instance of the <see cref="LagCompensator"/> class.
    /// </summary>
    /// <param name="historyCapacity">The power-of-two number of historical ticks retained (minimum 8). Defaults to 64 (~1.07 s at 60 Hz).</param>
    /// <param name="maxEntitiesPerTick">The maximum number of hitboxes recorded per tick. Defaults to 128.</param>
    /// <param name="maxUnlagTicks">The maximum allowed rewind window in ticks. Defaults to 15 (~250 ms at 60 Hz).</param>
    public LagCompensator(int historyCapacity = 64, int maxEntitiesPerTick = 128, int maxUnlagTicks = 15)
    {
        if (historyCapacity < 8 || (historyCapacity & (historyCapacity - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(historyCapacity), "historyCapacity must be a power of two and at least 8.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntitiesPerTick);
        ArgumentOutOfRangeException.ThrowIfNegative(maxUnlagTicks);

        HistoryCapacity = historyCapacity;
        MaxEntitiesPerTick = maxEntitiesPerTick;
        MaxUnlagTicks = maxUnlagTicks;
        _mask = historyCapacity - 1;

        _frameTicks = new NetTick[historyCapacity];
        _frameCounts = new int[historyCapacity];
        _frameValid = new bool[historyCapacity];
        _hitboxes = new HitboxSnapshot[checked(historyCapacity * maxEntitiesPerTick)];
    }

    /// <summary>Gets the number of historical tick slots in the ring.</summary>
    public int HistoryCapacity { get; }

    /// <summary>Gets the maximum number of hitboxes that can be recorded per tick.</summary>
    public int MaxEntitiesPerTick { get; }

    /// <summary>Gets or sets the maximum rewind age in ticks accepted by <see cref="RaycastRewound(NetTick, NetTick, Vector3, Vector3, float, out LagCompHit, NetEntityId)"/>.</summary>
    public int MaxUnlagTicks { get; set; }

    /// <summary>
    /// Begins recording hitboxes for <paramref name="tick"/>, resetting that ring slot's count.
    /// </summary>
    public void BeginTick(NetTick tick)
    {
        int slot = (int)(tick.Value & (uint)_mask);
        _frameTicks[slot] = tick;
        _frameCounts[slot] = 0;
        _frameValid[slot] = true;
    }

    /// <summary>
    /// Appends a single <see cref="HitboxSnapshot"/> to <paramref name="tick"/>'s frame without allocating.
    /// </summary>
    public bool TryRecordHitbox(NetTick tick, in HitboxSnapshot hitbox)
    {
        int slot = (int)(tick.Value & (uint)_mask);
        if (!_frameValid[slot] || _frameTicks[slot] != tick)
        {
            BeginTick(tick);
        }

        int count = _frameCounts[slot];
        if (count >= MaxEntitiesPerTick)
        {
            return false;
        }

        _hitboxes[(slot * MaxEntitiesPerTick) + count] = hitbox;
        _frameCounts[slot] = count + 1;
        return true;
    }

    /// <summary>
    /// Records a full span of hitboxes for <paramref name="tick"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The frame exceeds <see cref="MaxEntitiesPerTick"/>. History is unchanged.</exception>
    public void RecordTick(NetTick tick, ReadOnlySpan<HitboxSnapshot> hitboxes)
    {
        if (hitboxes.Length > MaxEntitiesPerTick)
        {
            throw new ArgumentException($"Frame exceeds {nameof(MaxEntitiesPerTick)} ({MaxEntitiesPerTick}).", nameof(hitboxes));
        }

        BeginTick(tick);
        int slot = (int)(tick.Value & (uint)_mask);
        hitboxes.CopyTo(_hitboxes.AsSpan(slot * MaxEntitiesPerTick, hitboxes.Length));
        _frameCounts[slot] = hitboxes.Length;
    }

    /// <summary>
    /// Performs a query-based rewound raycast at <paramref name="targetTick"/> without mutating live world or physics state.
    /// Queries older than <see cref="MaxUnlagTicks"/> or in the future relative to <paramref name="currentServerTick"/> are rejected.
    /// </summary>
    /// <param name="targetTick">The historical server tick to rewind to.</param>
    /// <param name="currentServerTick">The current authoritative server tick.</param>
    /// <param name="origin">The world-space ray origin.</param>
    /// <param name="direction">The world-space ray direction.</param>
    /// <param name="maxDistance">The maximum raycast distance in meters.</param>
    /// <param name="hit">Receives the closest hit if an intersection occurred.</param>
    /// <param name="ignoreEntity">Optional <see cref="NetEntityId"/> to exclude from intersection (for example, the shooter's own hitbox).</param>
    public bool RaycastRewound(
        NetTick targetTick,
        NetTick currentServerTick,
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        out LagCompHit hit,
        NetEntityId ignoreEntity = default)
    {
        return RaycastRewound(targetTick, 0f, currentServerTick, origin, direction, maxDistance, out hit, ignoreEntity);
    }

    /// <summary>
    /// Performs a query-based rewound raycast interpolated between <paramref name="targetTick"/> and <c>targetTick + 1</c> by <paramref name="subTickAlpha"/> in <c>[0, 1]</c>.
    /// Queries older than <see cref="MaxUnlagTicks"/> or in the future relative to <paramref name="currentServerTick"/> are rejected.
    /// </summary>
    /// <param name="targetTick">The historical server tick to rewind to.</param>
    /// <param name="subTickAlpha">The interpolation factor in <c>[0, 1]</c> between <paramref name="targetTick"/> and <c>targetTick + 1</c>.</param>
    /// <param name="currentServerTick">The current authoritative server tick.</param>
    /// <param name="origin">The world-space ray origin.</param>
    /// <param name="direction">The world-space ray direction.</param>
    /// <param name="maxDistance">The maximum raycast distance in meters.</param>
    /// <param name="hit">Receives the closest hit if an intersection occurred.</param>
    /// <param name="ignoreEntity">Optional <see cref="NetEntityId"/> to exclude from intersection (for example, the shooter's own hitbox).</param>
    public bool RaycastRewound(
        NetTick targetTick,
        float subTickAlpha,
        NetTick currentServerTick,
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        out LagCompHit hit,
        NetEntityId ignoreEntity = default)
    {
        hit = default;
        if (maxDistance <= 0f || !float.IsFinite(maxDistance))
        {
            return false;
        }

        float dirLenSq = direction.LengthSquared();
        if (dirLenSq < 1e-12f || !float.IsFinite(dirLenSq))
        {
            return false;
        }

        int ageTicks = currentServerTick.Difference(targetTick);
        if (ageTicks < 0 || ageTicks > MaxUnlagTicks)
        {
            return false;
        }

        float alpha = System.Math.Clamp(subTickAlpha, 0f, 1f);
        if (!TryGetFrameSlice(targetTick, out int baseOffsetA, out int countA))
        {
            return false;
        }

        int baseOffsetB = 0;
        int countB = 0;
        bool hasNext = alpha > 1e-5f &&
                       targetTick.Difference(currentServerTick) < 0 &&
                       TryGetFrameSlice(targetTick.Add(1u), out baseOffsetB, out countB);

        Vector3 dir = direction / MathF.Sqrt(dirLenSq);
        float closestDist = maxDistance;
        bool found = false;
        NetEntityId bestEntity = NetEntityId.Invalid;
        Vector3 bestPoint = Vector3.Zero;
        Vector3 bestNormal = Vector3.UnitY;

        for (int i = 0; i < countA; i++)
        {
            HitboxSnapshot box = _hitboxes[baseOffsetA + i];
            if (ignoreEntity.IsValid && box.NetId == ignoreEntity)
            {
                continue;
            }

            if (hasNext && TryFindMatchingHitbox(baseOffsetB, countB, box.NetId, out HitboxSnapshot boxNext))
            {
                box = InterpolateHitbox(in box, in boxNext, alpha);
            }

            if (IntersectRayHitbox(origin, dir, closestDist, in box, out float dist, out Vector3 normal))
            {
                closestDist = dist;
                bestEntity = box.NetId;
                bestPoint = origin + (dir * dist);
                bestNormal = normal;
                found = true;
            }
        }

        if (!found)
        {
            return false;
        }

        hit = new LagCompHit(bestEntity, closestDist, bestPoint, bestNormal, targetTick);
        return true;
    }

    /// <summary>
    /// Clears all recorded hitbox history.
    /// </summary>
    public void Clear()
    {
        Array.Clear(_frameValid);
        Array.Clear(_frameCounts);
    }

    private bool TryGetFrameSlice(NetTick tick, out int baseOffset, out int count)
    {
        int slot = (int)(tick.Value & (uint)_mask);
        if (_frameValid[slot] && _frameTicks[slot] == tick)
        {
            baseOffset = slot * MaxEntitiesPerTick;
            count = _frameCounts[slot];
            return true;
        }

        baseOffset = 0;
        count = 0;
        return false;
    }

    private bool TryFindMatchingHitbox(int baseOffset, int count, NetEntityId netId, out HitboxSnapshot match)
    {
        for (int i = 0; i < count; i++)
        {
            HitboxSnapshot candidate = _hitboxes[baseOffset + i];
            if (candidate.NetId == netId)
            {
                match = candidate;
                return true;
            }
        }

        match = default;
        return false;
    }

    private static HitboxSnapshot InterpolateHitbox(in HitboxSnapshot a, in HitboxSnapshot b, float alpha)
    {
        Vector3 axis = Vector3.Lerp(a.Axis, b.Axis, alpha);
        axis = axis.LengthSquared() > 1e-6f ? Vector3.Normalize(axis) : a.Axis;
        return new HitboxSnapshot(
            a.NetId,
            Vector3.Lerp(a.Center, b.Center, alpha),
            a.Radius + ((b.Radius - a.Radius) * alpha),
            a.HalfHeight + ((b.HalfHeight - a.HalfHeight) * alpha),
            axis);
    }

    private static bool IntersectRayHitbox(
        Vector3 origin,
        Vector3 dir,
        float maxDist,
        in HitboxSnapshot box,
        out float distance,
        out Vector3 normal)
    {
        if (box.Radius <= 0f)
        {
            distance = 0f;
            normal = Vector3.UnitY;
            return false;
        }

        if (box.HalfHeight <= 1e-5f)
        {
            return IntersectRaySphere(origin, dir, maxDist, box.Center, box.Radius, out distance, out normal);
        }

        Vector3 axis = box.Axis.LengthSquared() > 1e-6f ? Vector3.Normalize(box.Axis) : Vector3.UnitY;
        Vector3 pA = box.Center - (axis * box.HalfHeight);
        Vector3 pB = box.Center + (axis * box.HalfHeight);
        return IntersectRayCapsule(origin, dir, maxDist, pA, pB, box.Radius, out distance, out normal);
    }

    private static bool IntersectRaySphere(
        Vector3 origin,
        Vector3 dir,
        float maxDist,
        Vector3 center,
        float radius,
        out float distance,
        out Vector3 normal)
    {
        Vector3 oc = origin - center;
        float b = Vector3.Dot(oc, dir);
        float c = Vector3.Dot(oc, oc) - (radius * radius);

        if (c <= 0f)
        {
            distance = 0f;
            normal = oc.LengthSquared() > 1e-8f ? Vector3.Normalize(oc) : -dir;
            return true;
        }

        if (b > 0f)
        {
            distance = 0f;
            normal = Vector3.UnitY;
            return false;
        }

        float disc = (b * b) - c;
        if (disc < 0f)
        {
            distance = 0f;
            normal = Vector3.UnitY;
            return false;
        }

        float t = -b - MathF.Sqrt(disc);
        if (t < 0f || t > maxDist)
        {
            distance = 0f;
            normal = Vector3.UnitY;
            return false;
        }

        distance = t;
        Vector3 hitPoint = origin + (dir * t);
        Vector3 n = hitPoint - center;
        normal = n.LengthSquared() > 1e-8f ? Vector3.Normalize(n) : -dir;
        return true;
    }

    private static bool IntersectRayCapsule(
        Vector3 origin,
        Vector3 dir,
        float maxDist,
        Vector3 pA,
        Vector3 pB,
        float radius,
        out float distance,
        out Vector3 normal)
    {
        Vector3 ab = pB - pA;
        float abLenSq = Vector3.Dot(ab, ab);
        if (abLenSq < 1e-8f)
        {
            return IntersectRaySphere(origin, dir, maxDist, pA, radius, out distance, out normal);
        }

        float bestT = maxDist;
        bool hit = false;
        Vector3 bestNormal = Vector3.UnitY;

        // 1. Test infinite cylinder clipped to segment [pA, pB].
        Vector3 ao = origin - pA;
        float abDotD = Vector3.Dot(ab, dir);
        float abDotAo = Vector3.Dot(ab, ao);

        Vector3 dPerp = dir - (ab * (abDotD / abLenSq));
        Vector3 aoPerp = ao - (ab * (abDotAo / abLenSq));

        float aCoeff = Vector3.Dot(dPerp, dPerp);
        float bCoeff = Vector3.Dot(dPerp, aoPerp);
        float cCoeff = Vector3.Dot(aoPerp, aoPerp) - (radius * radius);

        if (cCoeff <= 0f && abDotAo >= 0f && abDotAo <= abLenSq)
        {
            bestT = 0f;
            bestNormal = aoPerp.LengthSquared() > 1e-8f ? Vector3.Normalize(aoPerp) : -dir;
            hit = true;
        }
        else if (aCoeff > 1e-8f)
        {
            float disc = (bCoeff * bCoeff) - (aCoeff * cCoeff);
            if (disc >= 0f)
            {
                float t = (-bCoeff - MathF.Sqrt(disc)) / aCoeff;
                if (t >= 0f && t <= bestT)
                {
                    float proj = abDotAo + (t * abDotD);
                    if (proj >= 0f && proj <= abLenSq)
                    {
                        bestT = t;
                        Vector3 hitPt = origin + (dir * t);
                        Vector3 axisPt = pA + (ab * (proj / abLenSq));
                        Vector3 n = hitPt - axisPt;
                        bestNormal = n.LengthSquared() > 1e-8f ? Vector3.Normalize(n) : -dir;
                        hit = true;
                    }
                }
            }
        }

        // 2. Test both end-cap spheres.
        if (IntersectRaySphere(origin, dir, bestT, pA, radius, out float tA, out Vector3 nA))
        {
            bestT = tA;
            bestNormal = nA;
            hit = true;
        }

        if (IntersectRaySphere(origin, dir, bestT, pB, radius, out float tB, out Vector3 nB))
        {
            bestT = tB;
            bestNormal = nB;
            hit = true;
        }

        distance = bestT;
        normal = bestNormal;
        return hit;
    }
}
