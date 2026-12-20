namespace Aibou.Benchmarks.GameplayGc;

internal sealed partial class RaidSimulation
{
    private void StepTargetingLoop()
    {
        for (int i = 0; i < _actors.Length; i++)
        {
            ref RaidActor actor = ref _actors[i];
            if (!actor.Alive || actor.Cooldown > 0)
            {
                continue;
            }

            int count = GatherNeighbors(actor.X >> CellShift, actor.Y >> CellShift, _neighborScratch, TargetCellRadius);

            int bestId = -1;
            long bestScore = long.MaxValue;

            foreach (int candidateId in _neighborScratch.AsSpan(0, count))
            {
                if (!TryScoreTarget(in actor, in _actors[candidateId], out long score))
                {
                    continue;
                }

                if (bestId < 0 || score < bestScore || (score == bestScore && candidateId < bestId))
                {
                    bestScore = score;
                    bestId = candidateId;
                }
            }

            actor.TargetId = bestId;
        }
    }

    private void StepProjectilesLoop(int tick)
    {
        for (int entityIdx = 0; entityIdx < _entities.Length; entityIdx++)
        {
            if (!_entities[entityIdx].Active || _entities[entityIdx].Kind != RaidEntityKind.Projectile)
            {
                continue;
            }

            int ownerId = _entities[entityIdx].OwnerId;
            int ownerFaction = ownerId >= 0 && ownerId < _actors.Length ? _actors[ownerId].Faction : -1;
            int ex = _entities[entityIdx].X;
            int ey = _entities[entityIdx].Y;
            int cellX = ex >> CellShift;
            int cellY = ey >> CellShift;
            int minX = cellX > 0 ? cellX - 1 : 0;
            int maxX = cellX < (GridDim - 1) ? cellX + 1 : GridDim - 1;
            int minY = cellY > 0 ? cellY - 1 : 0;
            int maxY = cellY < (GridDim - 1) ? cellY + 1 : GridDim - 1;

            int bestId = -1;
            long bestDistSq = long.MaxValue;

            for (int gy = minY; gy <= maxY; gy++)
            {
                int rowBase = gy * GridDim;
                for (int gx = minX; gx <= maxX; gx++)
                {
                    int cell = rowBase + gx;
                    int start = _cellStarts[cell];
                    int end = _cellStarts[cell + 1];
                    for (int idx = start; idx < end; idx++)
                    {
                        int actorId = _cellActors[idx];
                        ref readonly RaidActor candidate = ref _actors[actorId];
                        if (!candidate.Alive || candidate.Faction == ownerFaction)
                        {
                            continue;
                        }

                        long distSq = DistanceSq(ex, ey, candidate.X, candidate.Y);
                        if (distSq > ProjectileHitRadiusSq)
                        {
                            continue;
                        }

                        if (bestId < 0 || distSq < bestDistSq || (distSq == bestDistSq && actorId < bestId))
                        {
                            bestDistSq = distSq;
                            bestId = actorId;
                        }
                    }
                }
            }

            if (bestId >= 0)
            {
                ResolveProjectileHit(entityIdx, bestId, tick);
            }
        }
    }

    private void StepEffectsAndHazardsLoop(int tick)
    {
        for (int entityIdx = 0; entityIdx < _entities.Length; entityIdx++)
        {
            if (_entities[entityIdx].Active && _entities[entityIdx].Kind == RaidEntityKind.StatusEffect)
            {
                ApplyStatusEffectTick(entityIdx, tick);
            }
        }

        for (int entityIdx = 0; entityIdx < _entities.Length; entityIdx++)
        {
            if (!_entities[entityIdx].Active || _entities[entityIdx].Kind != RaidEntityKind.Hazard)
            {
                continue;
            }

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
            int cellX = hx >> CellShift;
            int cellY = hy >> CellShift;
            int minX = cellX > 0 ? cellX - 1 : 0;
            int maxX = cellX < (GridDim - 1) ? cellX + 1 : GridDim - 1;
            int minY = cellY > 0 ? cellY - 1 : 0;
            int maxY = cellY < (GridDim - 1) ? cellY + 1 : GridDim - 1;

            int victimCount = 0;
            for (int gy = minY; gy <= maxY; gy++)
            {
                int rowBase = gy * GridDim;
                for (int gx = minX; gx <= maxX; gx++)
                {
                    int cell = rowBase + gx;
                    int start = _cellStarts[cell];
                    int end = _cellStarts[cell + 1];
                    for (int idx = start; idx < end; idx++)
                    {
                        int actorId = _cellActors[idx];
                        ref readonly RaidActor candidate = ref _actors[actorId];
                        if (candidate.Alive && DistanceSq(hx, hy, candidate.X, candidate.Y) <= HazardRadiusSq)
                        {
                            _victimScratch[victimCount++] = actorId;
                        }
                    }
                }
            }

            if (victimCount > 1)
            {
                Array.Sort(_victimScratch, 0, victimCount);
            }

            for (int v = 0; v < victimCount; v++)
            {
                ApplyHazardHit(entityIdx, _victimScratch[v], tick);
            }
        }
    }

    private void StepPartyThreatLoop()
    {
        DecayActorThreat();

        for (int p = 0; p < _partyCount; p++)
        {
            int start = p * PartySize;
            int end = Math.Min(start + PartySize, _actors.Length);

            int aliveCount = 0;
            long totalHp = 0;
            int lowestHp = int.MaxValue;
            int lowestId = -1;

            int top0Threat = int.MinValue;
            int top0Id = -1;
            int top1Threat = int.MinValue;
            int top1Id = -1;
            int top2Threat = int.MinValue;
            int top2Id = -1;

            for (int i = start; i < end; i++)
            {
                ref readonly RaidActor actor = ref _actors[i];
                if (!actor.Alive)
                {
                    continue;
                }

                aliveCount++;
                totalHp += actor.Hp;
                if (actor.Hp < lowestHp || (actor.Hp == lowestHp && actor.Id < lowestId))
                {
                    lowestHp = actor.Hp;
                    lowestId = actor.Id;
                }

                int threat = actor.Threat;
                int id = actor.Id;
                if (top0Id < 0 || threat > top0Threat || (threat == top0Threat && id < top0Id))
                {
                    top2Threat = top1Threat;
                    top2Id = top1Id;
                    top1Threat = top0Threat;
                    top1Id = top0Id;
                    top0Threat = threat;
                    top0Id = id;
                }
                else if (top1Id < 0 || threat > top1Threat || (threat == top1Threat && id < top1Id))
                {
                    top2Threat = top1Threat;
                    top2Id = top1Id;
                    top1Threat = threat;
                    top1Id = id;
                }
                else if (top2Id < 0 || threat > top2Threat || (threat == top2Threat && id < top2Id))
                {
                    top2Threat = threat;
                    top2Id = id;
                }
            }

            if (aliveCount == 0)
            {
                _partySummaries[p] = RaidPartySummary.Empty;
                continue;
            }

            long topThreatSum = top0Threat;
            if (top1Id >= 0)
            {
                topThreatSum += top1Threat;
            }

            if (top2Id >= 0)
            {
                topThreatSum += top2Threat;
            }

            _partySummaries[p] = new RaidPartySummary(
                aliveCount,
                totalHp,
                lowestId,
                top0Id,
                topThreatSum);
        }
    }

    private void StepRaidBurstLoop(int tick)
    {
        int burstTargetCount = Math.Min(64, Math.Max(4, _actors.Length / 8));
        int selectedTargets = 0;

        for (int i = 0; i < _actors.Length; i++)
        {
            ref readonly RaidActor actor = ref _actors[i];
            if (!actor.Alive || actor.Faction != 0)
            {
                continue;
            }

            int pos = selectedTargets < burstTargetCount ? selectedTargets : burstTargetCount - 1;
            if (selectedTargets == burstTargetCount)
            {
                ref readonly RaidActor last = ref _actors[_burstTargetScratch[pos]];
                if (actor.Threat < last.Threat || (actor.Threat == last.Threat && actor.Id >= last.Id))
                {
                    continue;
                }
            }
            else
            {
                selectedTargets++;
            }

            while (pos > 0)
            {
                ref readonly RaidActor prev = ref _actors[_burstTargetScratch[pos - 1]];
                if (actor.Threat > prev.Threat || (actor.Threat == prev.Threat && actor.Id < prev.Id))
                {
                    _burstTargetScratch[pos] = _burstTargetScratch[pos - 1];
                    pos--;
                }
                else
                {
                    break;
                }
            }

            _burstTargetScratch[pos] = actor.Id;
        }

        for (int r = 0; r < selectedTargets; r++)
        {
            ApplyBurstStrike(_burstTargetScratch[r], r, tick);
        }

        int burstHealCount = Math.Min(32, Math.Max(2, _actors.Length / 16));
        int selectedWounded = 0;

        for (int i = 0; i < _actors.Length; i++)
        {
            ref readonly RaidActor actor = ref _actors[i];
            if (!actor.Alive || actor.Faction != 0 || actor.Hp >= actor.MaxHp)
            {
                continue;
            }

            long score = ((long)actor.Hp * 1000L) / actor.MaxHp;
            int pos = selectedWounded < burstHealCount ? selectedWounded : burstHealCount - 1;
            if (selectedWounded == burstHealCount)
            {
                RaidTargetCandidate last = _burstWoundedScratch[pos];
                if (score > last.Score || (score == last.Score && actor.Id >= last.ActorId))
                {
                    continue;
                }
            }
            else
            {
                selectedWounded++;
            }

            while (pos > 0)
            {
                RaidTargetCandidate prev = _burstWoundedScratch[pos - 1];
                if (score < prev.Score || (score == prev.Score && actor.Id < prev.ActorId))
                {
                    _burstWoundedScratch[pos] = prev;
                    pos--;
                }
                else
                {
                    break;
                }
            }

            _burstWoundedScratch[pos] = new RaidTargetCandidate(actor.Id, score, true);
        }

        for (int w = 0; w < selectedWounded; w++)
        {
            ApplyBurstEmergencyHeal(_burstWoundedScratch[w].ActorId, tick);
        }
    }

    private void StepLootPickupLoop(int tick)
    {
        for (int entityIdx = 0; entityIdx < _entities.Length; entityIdx++)
        {
            if (!_entities[entityIdx].Active || _entities[entityIdx].Kind != RaidEntityKind.LootDrop)
            {
                continue;
            }

            _entities[entityIdx].RemainingTicks--;
            if (_entities[entityIdx].RemainingTicks <= 0)
            {
                _entities[entityIdx].Active = false;
                _entities[entityIdx].RemainingTicks = 0;
                continue;
            }

            int lx = _entities[entityIdx].X;
            int ly = _entities[entityIdx].Y;
            int cellX = lx >> CellShift;
            int cellY = ly >> CellShift;
            int minX = cellX > 0 ? cellX - 1 : 0;
            int maxX = cellX < (GridDim - 1) ? cellX + 1 : GridDim - 1;
            int minY = cellY > 0 ? cellY - 1 : 0;
            int maxY = cellY < (GridDim - 1) ? cellY + 1 : GridDim - 1;

            int bestId = -1;
            long bestDistSq = long.MaxValue;

            for (int gy = minY; gy <= maxY; gy++)
            {
                int rowBase = gy * GridDim;
                for (int gx = minX; gx <= maxX; gx++)
                {
                    int cell = rowBase + gx;
                    int start = _cellStarts[cell];
                    int end = _cellStarts[cell + 1];
                    for (int idx = start; idx < end; idx++)
                    {
                        int actorId = _cellActors[idx];
                        ref readonly RaidActor candidate = ref _actors[actorId];
                        if (!candidate.Alive || candidate.Faction != 0)
                        {
                            continue;
                        }

                        long distSq = DistanceSq(lx, ly, candidate.X, candidate.Y);
                        if (distSq > LootPickupRadiusSq)
                        {
                            continue;
                        }

                        if (bestId < 0 || distSq < bestDistSq || (distSq == bestDistSq && actorId < bestId))
                        {
                            bestDistSq = distSq;
                            bestId = actorId;
                        }
                    }
                }
            }

            if (bestId >= 0)
            {
                ResolveLootPickup(entityIdx, bestId, tick);
            }
        }
    }

    private ulong StepCombatLogLoop()
    {
        int selected = 0;
        for (int i = 0; i < _tickEventCount; i++)
        {
            ref readonly RaidCombatEvent ev = ref _tickEvents[i];
            if (ev.Amount <= 0)
            {
                continue;
            }

            int pos = selected < CombatLogTopK ? selected : CombatLogTopK - 1;
            if (selected == CombatLogTopK)
            {
                if (CompareCombatEventDesc(in ev, in _topEventScratch[pos]) >= 0)
                {
                    continue;
                }
            }
            else
            {
                selected++;
            }

            while (pos > 0 && CompareCombatEventDesc(in ev, in _topEventScratch[pos - 1]) < 0)
            {
                _topEventScratch[pos] = _topEventScratch[pos - 1];
                pos--;
            }

            _topEventScratch[pos] = ev;
        }

        ulong logDigest = 0x9E3779B97F4A7C15UL;
        for (int i = 0; i < selected; i++)
        {
            logDigest = RecordCombatLogEvent(logDigest, in _topEventScratch[i]);
        }

        return logDigest;
    }
}
