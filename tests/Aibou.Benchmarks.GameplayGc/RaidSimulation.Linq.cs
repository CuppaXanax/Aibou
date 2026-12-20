namespace Aibou.Benchmarks.GameplayGc;

internal sealed partial class RaidSimulation
{
    private IEnumerable<int> GetNeighborActorsLinq(int cellX, int cellY, int radius = 1)
    {
        int count = GatherNeighbors(cellX, cellY, _neighborScratch, radius);
        return _neighborScratch.Take(count);
    }

    private void StepTargetingLinq()
    {
        for (int i = 0; i < _actors.Length; i++)
        {
            if (!_actors[i].Alive || _actors[i].Cooldown > 0)
            {
                continue;
            }

            int actorIdx = i;
            int cellX = _actors[actorIdx].X >> CellShift;
            int cellY = _actors[actorIdx].Y >> CellShift;

            RaidTargetCandidate best = GetNeighborActorsLinq(cellX, cellY, TargetCellRadius)
                .Select(id =>
                {
                    bool valid = TryScoreTarget(in _actors[actorIdx], in _actors[id], out long score);
                    return new RaidTargetCandidate(id, score, valid);
                })
                .Where(static c => c.Valid)
                .OrderBy(static c => c.Score)
                .ThenBy(static c => c.ActorId)
                .FirstOrDefault();

            _actors[actorIdx].TargetId = best.Valid ? best.ActorId : -1;
        }
    }

    private void StepProjectilesLinq(int tick)
    {
        List<int> activeProjectiles = Enumerable.Range(0, _entities.Length)
            .Where(idx => _entities[idx].Active && _entities[idx].Kind == RaidEntityKind.Projectile)
            .ToList();

        foreach (int entityIdx in activeProjectiles)
        {
            int ownerId = _entities[entityIdx].OwnerId;
            int ownerFaction = ownerId >= 0 && ownerId < _actors.Length ? _actors[ownerId].Faction : -1;
            int ex = _entities[entityIdx].X;
            int ey = _entities[entityIdx].Y;

            RaidTargetCandidate hit = GetNeighborActorsLinq(ex >> CellShift, ey >> CellShift)
                .Where(id => _actors[id].Alive && _actors[id].Faction != ownerFaction)
                .Select(id => new RaidTargetCandidate(id, DistanceSq(ex, ey, _actors[id].X, _actors[id].Y), true))
                .Where(static c => c.Score <= ProjectileHitRadiusSq)
                .OrderBy(static c => c.Score)
                .ThenBy(static c => c.ActorId)
                .FirstOrDefault();

            if (hit.Valid)
            {
                ResolveProjectileHit(entityIdx, hit.ActorId, tick);
            }
        }
    }

    private void StepEffectsAndHazardsLinq(int tick)
    {
        List<int> statusEffects = Enumerable.Range(0, _entities.Length)
            .Where(idx => _entities[idx].Active && _entities[idx].Kind == RaidEntityKind.StatusEffect)
            .ToList();

        foreach (int entityIdx in statusEffects)
        {
            ApplyStatusEffectTick(entityIdx, tick);
        }

        List<int> hazards = Enumerable.Range(0, _entities.Length)
            .Where(idx => _entities[idx].Active && _entities[idx].Kind == RaidEntityKind.Hazard)
            .ToList();

        foreach (int entityIdx in hazards)
        {
            _entities[entityIdx].RemainingTicks--;
            if (_entities[entityIdx].RemainingTicks <= 0)
            {
                _entities[entityIdx].Active = false;
                _entities[entityIdx].RemainingTicks = 0;
                continue;
            }

            if (((tick + _entities[entityIdx].Id) % _hazardTickInterval) != 0)
            {
                continue;
            }

            int hx = _entities[entityIdx].X;
            int hy = _entities[entityIdx].Y;
            List<int> victims = GetNeighborActorsLinq(hx >> CellShift, hy >> CellShift)
                .Where(id => _actors[id].Alive && DistanceSq(hx, hy, _actors[id].X, _actors[id].Y) <= HazardRadiusSq)
                .OrderBy(static id => id)
                .ToList();

            foreach (int actorId in victims)
            {
                ApplyHazardHit(entityIdx, actorId, tick);
            }
        }
    }

    private void StepPartyThreatLinq()
    {
        DecayActorThreat();

        for (int p = 0; p < _partyCount; p++)
        {
            _partySummaries[p] = RaidPartySummary.Empty;
        }

        foreach (IGrouping<int, RaidActor> group in _actors.Where(static a => a.Alive).GroupBy(static a => a.PartyId))
        {
            int partyId = group.Key;
            int aliveCount = group.Count();
            long totalHp = group.Sum(static a => (long)a.Hp);
            RaidActor lowest = group
                .OrderBy(static a => a.Hp)
                .ThenBy(static a => a.Id)
                .First();
            List<RaidActor> topThreats = group
                .OrderByDescending(static a => a.Threat)
                .ThenBy(static a => a.Id)
                .Take(3)
                .ToList();
            long topThreatSum = topThreats.Sum(static a => (long)a.Threat);

            _partySummaries[partyId] = new RaidPartySummary(
                aliveCount,
                totalHp,
                lowest.Id,
                topThreats[0].Id,
                topThreatSum);
        }
    }

    private void StepRaidBurstLinq(int tick)
    {
        int burstTargetCount = Math.Min(64, Math.Max(4, _actors.Length / 8));
        List<int> burstTargets = _actors
            .Where(static a => a.Alive && a.Faction == 0)
            .OrderByDescending(static a => a.Threat)
            .ThenBy(static a => a.Id)
            .Take(burstTargetCount)
            .Select(static a => a.Id)
            .ToList();

        for (int r = 0; r < burstTargets.Count; r++)
        {
            ApplyBurstStrike(burstTargets[r], r, tick);
        }

        int burstHealCount = Math.Min(32, Math.Max(2, _actors.Length / 16));
        List<int> woundedTargets = _actors
            .Where(static a => a.Alive && a.Faction == 0 && a.Hp < a.MaxHp)
            .Select(static a => new RaidTargetCandidate(a.Id, ((long)a.Hp * 1000L) / a.MaxHp, true))
            .OrderBy(static c => c.Score)
            .ThenBy(static c => c.ActorId)
            .Take(burstHealCount)
            .Select(static c => c.ActorId)
            .ToList();

        foreach (int actorId in woundedTargets)
        {
            ApplyBurstEmergencyHeal(actorId, tick);
        }
    }

    private void StepLootPickupLinq(int tick)
    {
        List<int> activeLoot = Enumerable.Range(0, _entities.Length)
            .Where(idx => _entities[idx].Active && _entities[idx].Kind == RaidEntityKind.LootDrop)
            .ToList();

        foreach (int entityIdx in activeLoot)
        {
            _entities[entityIdx].RemainingTicks--;
            if (_entities[entityIdx].RemainingTicks <= 0)
            {
                _entities[entityIdx].Active = false;
                _entities[entityIdx].RemainingTicks = 0;
                continue;
            }

            int lx = _entities[entityIdx].X;
            int ly = _entities[entityIdx].Y;
            RaidTargetCandidate picker = GetNeighborActorsLinq(lx >> CellShift, ly >> CellShift)
                .Where(id => _actors[id].Alive && _actors[id].Faction == 0)
                .Select(id => new RaidTargetCandidate(id, DistanceSq(lx, ly, _actors[id].X, _actors[id].Y), true))
                .Where(static c => c.Score <= LootPickupRadiusSq)
                .OrderBy(static c => c.Score)
                .ThenBy(static c => c.ActorId)
                .FirstOrDefault();

            if (picker.Valid)
            {
                ResolveLootPickup(entityIdx, picker.ActorId, tick);
            }
        }
    }

    private ulong StepCombatLogLinq()
    {
        List<RaidCombatEvent> topEvents = _tickEvents
            .Take(_tickEventCount)
            .Where(static e => e.Amount > 0)
            .OrderByDescending(static e => e.Amount)
            .ThenBy(static e => e.Kind)
            .ThenBy(static e => e.Sequence)
            .Take(CombatLogTopK)
            .ToList();

        ulong logDigest = 0x9E3779B97F4A7C15UL;
        foreach (RaidCombatEvent ev in topEvents)
        {
            logDigest = RecordCombatLogEvent(logDigest, in ev);
        }

        return logDigest;
    }
}
