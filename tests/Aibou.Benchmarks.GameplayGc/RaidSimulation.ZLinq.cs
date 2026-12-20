using ZLinq;

namespace Aibou.Benchmarks.GameplayGc;

internal sealed partial class RaidSimulation
{
    private void StepTargetingZLinq()
    {
        for (int i = 0; i < _actors.Length; i++)
        {
            if (!_actors[i].Alive || _actors[i].Cooldown > 0)
            {
                continue;
            }

            int actorIdx = i;
            int neighborCount = GatherNeighbors(_actors[actorIdx].X >> CellShift, _actors[actorIdx].Y >> CellShift, _neighborScratch, TargetCellRadius);
            if (neighborCount == 0)
            {
                _actors[actorIdx].TargetId = -1;
                continue;
            }

            RaidTargetCandidate best = _neighborScratch.AsMemory(0, neighborCount)
                .AsValueEnumerable()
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

    private void StepProjectilesZLinq(int tick)
    {
        foreach (int entityIdx in ValueEnumerable.Range(0, _entities.Length)
            .Where(idx => _entities[idx].Active && _entities[idx].Kind == RaidEntityKind.Projectile))
        {
            int ownerId = _entities[entityIdx].OwnerId;
            int ownerFaction = ownerId >= 0 && ownerId < _actors.Length ? _actors[ownerId].Faction : -1;
            int ex = _entities[entityIdx].X;
            int ey = _entities[entityIdx].Y;

            int neighborCount = GatherNeighbors(ex >> CellShift, ey >> CellShift, _neighborScratch);
            if (neighborCount == 0)
            {
                continue;
            }

            RaidTargetCandidate hit = _neighborScratch.AsMemory(0, neighborCount)
                .AsValueEnumerable()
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

    private void StepEffectsAndHazardsZLinq(int tick)
    {
        foreach (int entityIdx in ValueEnumerable.Range(0, _entities.Length)
            .Where(idx => _entities[idx].Active && _entities[idx].Kind == RaidEntityKind.StatusEffect))
        {
            ApplyStatusEffectTick(entityIdx, tick);
        }

        foreach (int entityIdx in ValueEnumerable.Range(0, _entities.Length)
            .Where(idx => _entities[idx].Active && _entities[idx].Kind == RaidEntityKind.Hazard))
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
            int neighborCount = GatherNeighbors(hx >> CellShift, hy >> CellShift, _neighborScratch);
            if (neighborCount == 0)
            {
                continue;
            }

            foreach (int actorId in _neighborScratch.AsMemory(0, neighborCount)
                .AsValueEnumerable()
                .Where(id => _actors[id].Alive && DistanceSq(hx, hy, _actors[id].X, _actors[id].Y) <= HazardRadiusSq)
                .OrderBy(static id => id))
            {
                ApplyHazardHit(entityIdx, actorId, tick);
            }
        }
    }

    private void StepPartyThreatZLinq()
    {
        DecayActorThreat();

        for (int p = 0; p < _partyCount; p++)
        {
            int start = p * PartySize;
            int length = Math.Min(PartySize, _actors.Length - start);

            int aliveCount = 0;
            long totalHp = 0;
            int lowestHp = int.MaxValue;
            int lowestId = -1;

            foreach (RaidActor actor in _actors.AsMemory(start, length)
                .AsValueEnumerable()
                .Where(static a => a.Alive))
            {
                aliveCount++;
                totalHp += actor.Hp;
                if (actor.Hp < lowestHp || (actor.Hp == lowestHp && actor.Id < lowestId))
                {
                    lowestHp = actor.Hp;
                    lowestId = actor.Id;
                }
            }

            if (aliveCount == 0)
            {
                _partySummaries[p] = RaidPartySummary.Empty;
                continue;
            }

            int topThreatActorId = -1;
            long topThreatSum = 0;
            foreach (RaidActor actor in _actors.AsMemory(start, length)
                .AsValueEnumerable()
                .Where(static a => a.Alive)
                .OrderByDescending(static a => a.Threat)
                .ThenBy(static a => a.Id)
                .Take(3))
            {
                if (topThreatActorId < 0)
                {
                    topThreatActorId = actor.Id;
                }

                topThreatSum += actor.Threat;
            }

            _partySummaries[p] = new RaidPartySummary(
                aliveCount,
                totalHp,
                lowestId,
                topThreatActorId,
                topThreatSum);
        }
    }

    private void StepRaidBurstZLinq(int tick)
    {
        int burstTargetCount = Math.Min(64, Math.Max(4, _actors.Length / 8));
        int selectedTargets = 0;
        foreach (RaidActor actor in _actors.AsValueEnumerable()
            .Where(static a => a.Alive && a.Faction == 0)
            .OrderByDescending(static a => a.Threat)
            .ThenBy(static a => a.Id)
            .Take(burstTargetCount))
        {
            _burstTargetScratch[selectedTargets++] = actor.Id;
        }

        for (int r = 0; r < selectedTargets; r++)
        {
            ApplyBurstStrike(_burstTargetScratch[r], r, tick);
        }

        int burstHealCount = Math.Min(32, Math.Max(2, _actors.Length / 16));
        int selectedWounded = 0;
        foreach (RaidTargetCandidate candidate in _actors.AsValueEnumerable()
            .Where(static a => a.Alive && a.Faction == 0 && a.Hp < a.MaxHp)
            .Select(static a => new RaidTargetCandidate(a.Id, ((long)a.Hp * 1000L) / a.MaxHp, true))
            .OrderBy(static c => c.Score)
            .ThenBy(static c => c.ActorId)
            .Take(burstHealCount))
        {
            _burstTargetScratch[selectedWounded++] = candidate.ActorId;
        }

        for (int w = 0; w < selectedWounded; w++)
        {
            ApplyBurstEmergencyHeal(_burstTargetScratch[w], tick);
        }
    }

    private void StepLootPickupZLinq(int tick)
    {
        foreach (int entityIdx in ValueEnumerable.Range(0, _entities.Length)
            .Where(idx => _entities[idx].Active && _entities[idx].Kind == RaidEntityKind.LootDrop))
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
            int neighborCount = GatherNeighbors(lx >> CellShift, ly >> CellShift, _neighborScratch);
            if (neighborCount == 0)
            {
                continue;
            }

            RaidTargetCandidate picker = _neighborScratch.AsMemory(0, neighborCount)
                .AsValueEnumerable()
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

    private ulong StepCombatLogZLinq()
    {
        ulong logDigest = 0x9E3779B97F4A7C15UL;
        foreach (RaidCombatEvent ev in _tickEvents.AsMemory(0, _tickEventCount)
            .AsValueEnumerable()
            .Where(static e => e.Amount > 0)
            .OrderByDescending(static e => e.Amount)
            .ThenBy(static e => e.Kind)
            .ThenBy(static e => e.Sequence)
            .Take(CombatLogTopK))
        {
            logDigest = RecordCombatLogEvent(logDigest, in ev);
        }

        return logDigest;
    }
}
