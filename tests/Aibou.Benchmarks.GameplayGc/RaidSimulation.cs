namespace Aibou.Benchmarks.GameplayGc;

internal sealed partial class RaidSimulation
{
    internal const int WorldSize = 32768;
    private const int CellShift = 10;
    private const int GridDim = WorldSize >> CellShift;
    private const int CellCount = GridDim * GridDim;
    private const int PartySize = 8;
    private const int CombatLogCapacity = 512;
    private const int CombatLogTopK = 16;

    private const int AggroRange = 2800;
    private const int TargetCellRadius = (AggroRange + (1 << CellShift) - 1) >> CellShift;
    private const long AggroRangeSq = (long)AggroRange * AggroRange;
    private const long HealRangeSq = 2600L * 2600L;
    private const long MeleeRangeSq = 480L * 480L;
    private const long ProjectileHitRadiusSq = 360L * 360L;
    private const long HazardRadiusSq = 900L * 900L;
    private const long LootPickupRadiusSq = 640L * 640L;

    private readonly RaidMode _mode;
    private readonly int _seed;
    private readonly int _hz;
    private readonly int _burstInterval;
    private readonly int _waveInterval;
    private readonly int _actionCooldownBase;
    private readonly int _effectTickInterval;
    private readonly int _hazardTickInterval;
    private readonly int _actorSpeed;
    private readonly int _projectileSpeed;
    private readonly int _partyCount;

    private readonly RaidActor[] _actors;
    private readonly RaidEntity[] _entities;
    private readonly RaidPartySummary[] _partySummaries;
    private readonly RaidCombatEvent[] _combatLog;

    private readonly int[] _cellCounts;
    private readonly int[] _cellStarts;
    private readonly int[] _cellWriteOffsets;
    private readonly int[] _cellActors;

    private readonly int[] _neighborScratch;
    private readonly int[] _victimScratch;
    private readonly int[] _burstTargetScratch;
    private readonly RaidTargetCandidate[] _burstWoundedScratch;
    private readonly RaidCombatEvent[] _topEventScratch;

    private RaidCombatEvent[] _tickEvents;
    private int _tickEventCount;

    private int _entityAllocCursor;
    private int _combatLogCursor;
    private long _totalDamage;
    private long _totalHealing;
    private long _totalKills;
    private long _totalRespawns;
    private long _totalLootValue;
    private ulong _rollingDigest;

    private readonly CombatFeed? _feed;
    internal long ScriptBytes { get; private set; }

    internal RaidSimulation(RaidMode mode, int seed, int actors, int entities, int hz, bool scripts = false)
    {
        if (mode is not (RaidMode.Linq or RaidMode.ZLinq or RaidMode.Loop))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown raid simulation mode.");
        }

        if (actors <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(actors), actors, "Actor count must be positive.");
        }

        if (entities <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(entities), entities, "Entity capacity must be positive.");
        }

        if (hz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(hz), hz, "Simulation tick rate must be positive.");
        }

        _mode = mode;
        _feed = scripts ? new CombatFeed() : null;
        _seed = seed;
        _hz = hz;
        _burstInterval = 15 * hz;
        _waveInterval = 60 * hz;
        _actionCooldownBase = Math.Max(1, hz / 4);
        _effectTickInterval = Math.Max(1, hz / 4);
        _hazardTickInterval = Math.Max(1, hz / 2);
        _actorSpeed = Math.Max(4, 1800 / hz);
        _projectileSpeed = Math.Max(16, 7200 / hz);
        _partyCount = (actors + PartySize - 1) / PartySize;

        _actors = new RaidActor[actors];
        _entities = new RaidEntity[entities];
        _partySummaries = new RaidPartySummary[_partyCount];
        _combatLog = new RaidCombatEvent[CombatLogCapacity];

        _cellCounts = new int[CellCount];
        _cellStarts = new int[CellCount + 1];
        _cellWriteOffsets = new int[CellCount];
        _cellActors = new int[actors];

        _neighborScratch = new int[actors];
        _victimScratch = new int[actors];
        _burstTargetScratch = new int[actors];
        _burstWoundedScratch = new RaidTargetCandidate[actors];
        _topEventScratch = new RaidCombatEvent[CombatLogTopK];

        int initialEventCapacity = Math.Max(256, (actors * 4) + (entities / 2));
        _tickEvents = new RaidCombatEvent[initialEventCapacity];

        _rollingDigest = RaidRng.Fold(0xCBF29CE484222325UL, seed);
        InitializeActors();
        InitializeEntities();
        RebuildSpatialGrid();
    }

    internal ulong Step(int tick)
    {
        if (tick < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tick), tick, "Tick must be zero-based and non-negative.");
        }

        _tickEventCount = 0;

        StepMovementAndProjectiles(tick);
        RebuildSpatialGrid();

        switch (_mode)
        {
            case RaidMode.Linq:
                StepTargetingLinq();
                StepActions(tick);
                StepProjectilesLinq(tick);
                StepEffectsAndHazardsLinq(tick);
                StepPartyThreatLinq();
                if (tick > 0 && (tick % _burstInterval) == 0)
                {
                    StepRaidBurstLinq(tick);
                }

                StepDeathsAndLootDrops(tick);
                StepLootPickupLinq(tick);
                if (tick > 0 && (tick % _waveInterval) == 0)
                {
                    StepDeathAndRespawnWave(tick);
                }

                return FinalizeTickDigest(tick, StepCombatLogLinq());

            case RaidMode.ZLinq:
                StepTargetingZLinq();
                StepActions(tick);
                StepProjectilesZLinq(tick);
                StepEffectsAndHazardsZLinq(tick);
                StepPartyThreatZLinq();
                if (tick > 0 && (tick % _burstInterval) == 0)
                {
                    StepRaidBurstZLinq(tick);
                }

                StepDeathsAndLootDrops(tick);
                StepLootPickupZLinq(tick);
                if (tick > 0 && (tick % _waveInterval) == 0)
                {
                    StepDeathAndRespawnWave(tick);
                }

                return FinalizeTickDigest(tick, StepCombatLogZLinq());

            default:
                StepTargetingLoop();
                StepActions(tick);
                StepProjectilesLoop(tick);
                StepEffectsAndHazardsLoop(tick);
                StepPartyThreatLoop();
                if (tick > 0 && (tick % _burstInterval) == 0)
                {
                    StepRaidBurstLoop(tick);
                }

                StepDeathsAndLootDrops(tick);
                StepLootPickupLoop(tick);
                if (tick > 0 && (tick % _waveInterval) == 0)
                {
                    StepDeathAndRespawnWave(tick);
                }

                return FinalizeTickDigest(tick, StepCombatLogLoop());
        }
    }

    internal ulong StateHash()
    {
        ulong hash = 0xCBF29CE484222325UL;
        hash = RaidRng.Fold(hash, _rollingDigest);
        hash = RaidRng.Fold(hash, _entityAllocCursor);
        hash = RaidRng.Fold(hash, _combatLogCursor);
        hash = RaidRng.Fold(hash, _totalDamage);
        hash = RaidRng.Fold(hash, _totalHealing);
        hash = RaidRng.Fold(hash, _totalKills);
        hash = RaidRng.Fold(hash, _totalRespawns);
        hash = RaidRng.Fold(hash, _totalLootValue);

        for (int i = 0; i < _actors.Length; i++)
        {
            ref readonly RaidActor a = ref _actors[i];
            hash = RaidRng.Fold(hash, a.Id);
            hash = RaidRng.Fold(hash, a.Faction);
            hash = RaidRng.Fold(hash, a.PartyId);
            hash = RaidRng.Fold(hash, (int)a.Role);
            hash = RaidRng.Fold(hash, a.X);
            hash = RaidRng.Fold(hash, a.Y);
            hash = RaidRng.Fold(hash, a.Vx);
            hash = RaidRng.Fold(hash, a.Vy);
            hash = RaidRng.Fold(hash, a.Hp);
            hash = RaidRng.Fold(hash, a.MaxHp);
            hash = RaidRng.Fold(hash, a.Mana);
            hash = RaidRng.Fold(hash, a.MaxMana);
            hash = RaidRng.Fold(hash, a.Cooldown);
            hash = RaidRng.Fold(hash, a.TargetId);
            hash = RaidRng.Fold(hash, a.Threat);
            hash = RaidRng.Fold(hash, a.AttackPower);
            hash = RaidRng.Fold(hash, a.Defense);
            hash = RaidRng.Fold(hash, a.LootScore);
            hash = RaidRng.Fold(hash, a.Kills);
            hash = RaidRng.Fold(hash, a.Deaths);
            hash = RaidRng.Fold(hash, a.Alive ? 1 : 0);
        }

        for (int i = 0; i < _entities.Length; i++)
        {
            ref readonly RaidEntity e = ref _entities[i];
            hash = RaidRng.Fold(hash, e.Id);
            hash = RaidRng.Fold(hash, (int)e.Kind);
            hash = RaidRng.Fold(hash, e.OwnerId);
            hash = RaidRng.Fold(hash, e.TargetId);
            hash = RaidRng.Fold(hash, e.X);
            hash = RaidRng.Fold(hash, e.Y);
            hash = RaidRng.Fold(hash, e.Vx);
            hash = RaidRng.Fold(hash, e.Vy);
            hash = RaidRng.Fold(hash, e.Value);
            hash = RaidRng.Fold(hash, e.RemainingTicks);
            hash = RaidRng.Fold(hash, e.Tag);
            hash = RaidRng.Fold(hash, e.Active ? 1 : 0);
        }

        for (int i = 0; i < _partySummaries.Length; i++)
        {
            ref readonly RaidPartySummary p = ref _partySummaries[i];
            hash = RaidRng.Fold(hash, p.AliveCount);
            hash = RaidRng.Fold(hash, p.TotalHp);
            hash = RaidRng.Fold(hash, p.LowestHpActorId);
            hash = RaidRng.Fold(hash, p.TopThreatActorId);
            hash = RaidRng.Fold(hash, p.TopThreatSum);
        }

        for (int i = 0; i < _combatLog.Length; i++)
        {
            ref readonly RaidCombatEvent ev = ref _combatLog[i];
            hash = RaidRng.Fold(hash, ev.Tick);
            hash = RaidRng.Fold(hash, (int)ev.Kind);
            hash = RaidRng.Fold(hash, ev.SourceId);
            hash = RaidRng.Fold(hash, ev.TargetId);
            hash = RaidRng.Fold(hash, ev.Amount);
            hash = RaidRng.Fold(hash, ev.Sequence);
        }

        return hash;
    }

    internal int MaxHealth(int actor) => _actors[actor].MaxHp;

    internal int Health(int actor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(actor);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(actor, _actors.Length);
        return _actors[actor].Hp;
    }

    internal int PositionX(int actor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(actor);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(actor, _actors.Length);
        return _actors[actor].X;
    }

    internal int PositionY(int actor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(actor);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(actor, _actors.Length);
        return _actors[actor].Y;
    }

    private void InitializeActors()
    {
        int raidCount = _actors.Length == 1 ? 1 : Math.Max(1, (_actors.Length * 3) / 5);
        for (int i = 0; i < _actors.Length; i++)
        {
            int faction = i < raidCount ? 0 : 1;
            int partyId = i / PartySize;
            int roleRoll = i % 8;
            RaidRole role = roleRoll == 0
                ? RaidRole.Tank
                : roleRoll == 1
                    ? RaidRole.Healer
                    : RaidRole.Dps;

            int clusterX = (partyId % 8) * 3600 + 3200;
            int clusterY = ((partyId / 8) % 8) * 3600 + 3200;
            int jitterX = RaidRng.HashRange(_seed, 0, 1, i, -1200, 1201);
            int jitterY = RaidRng.HashRange(_seed, 0, 2, i, -1200, 1201);
            int x = ClampCoord(clusterX + jitterX + (faction == 1 ? 700 : -700));
            int y = ClampCoord(clusterY + jitterY);

            int maxHp = role switch
            {
                RaidRole.Tank => 4200 + RaidRng.HashRange(_seed, 0, 3, i, 0, 600),
                RaidRole.Healer => 2400 + RaidRng.HashRange(_seed, 0, 3, i, 0, 400),
                _ => 2800 + RaidRng.HashRange(_seed, 0, 3, i, 0, 500),
            };
            int maxMana = role == RaidRole.Healer ? 1200 : 600;
            int attackPower = role switch
            {
                RaidRole.Tank => 95 + RaidRng.HashRange(_seed, 0, 4, i, 0, 25),
                RaidRole.Healer => 110 + RaidRng.HashRange(_seed, 0, 4, i, 0, 30),
                _ => 140 + RaidRng.HashRange(_seed, 0, 4, i, 0, 45),
            };
            int defense = role == RaidRole.Tank ? 55 : 25;

            _actors[i] = new RaidActor
            {
                Id = i,
                Faction = faction,
                PartyId = partyId,
                Role = role,
                X = x,
                Y = y,
                Vx = RaidRng.HashRange(_seed, 0, 5, i, -_actorSpeed, _actorSpeed + 1),
                Vy = RaidRng.HashRange(_seed, 0, 6, i, -_actorSpeed, _actorSpeed + 1),
                Hp = maxHp,
                MaxHp = maxHp,
                Mana = maxMana,
                MaxMana = maxMana,
                Cooldown = RaidRng.HashRange(_seed, 0, 7, i, 0, _actionCooldownBase + 1),
                TargetId = -1,
                Threat = RaidRng.HashRange(_seed, 0, 8, i, 10, 120),
                AttackPower = attackPower,
                Defense = defense,
                LootScore = 0,
                Kills = 0,
                Deaths = 0,
                Alive = true,
            };
        }

        for (int p = 0; p < _partyCount; p++)
        {
            _partySummaries[p] = RaidPartySummary.Empty;
        }
    }

    private void InitializeEntities()
    {
        int initialActive = (_entities.Length * 3) / 5;
        for (int i = 0; i < _entities.Length; i++)
        {
            bool active = i < initialActive;
            int ownerId = i % _actors.Length;
            ref readonly RaidActor owner = ref _actors[ownerId];
            RaidEntityKind kind = (RaidEntityKind)(i % 4);

            int targetId = kind == RaidEntityKind.StatusEffect
                ? RaidRng.HashRange(_seed, 0, 11, i, 0, _actors.Length)
                : -1;
            int vx = kind == RaidEntityKind.Projectile
                ? RaidRng.HashRange(_seed, 0, 12, i, -_projectileSpeed, _projectileSpeed + 1)
                : 0;
            int vy = kind == RaidEntityKind.Projectile
                ? RaidRng.HashRange(_seed, 0, 13, i, -_projectileSpeed, _projectileSpeed + 1)
                : 0;
            if (kind == RaidEntityKind.Projectile && vx == 0 && vy == 0)
            {
                vx = _projectileSpeed;
            }

            int value = kind switch
            {
                RaidEntityKind.Projectile => 80 + RaidRng.HashRange(_seed, 0, 14, i, 0, 90),
                RaidEntityKind.StatusEffect => (i & 4) == 0
                    ? 28 + RaidRng.HashRange(_seed, 0, 14, i, 0, 35)
                    : -(24 + RaidRng.HashRange(_seed, 0, 14, i, 0, 35)),
                RaidEntityKind.Hazard => 35 + RaidRng.HashRange(_seed, 0, 14, i, 0, 45),
                _ => 50 + RaidRng.HashRange(_seed, 0, 14, i, 0, 200),
            };

            int remainingTicks = kind switch
            {
                RaidEntityKind.Projectile => Math.Max(4, _hz / 2) + RaidRng.HashRange(_seed, 0, 15, i, 0, Math.Max(2, _hz)),
                RaidEntityKind.StatusEffect => (_hz * 4) + RaidRng.HashRange(_seed, 0, 15, i, 0, _hz * 6),
                RaidEntityKind.Hazard => (_hz * 6) + RaidRng.HashRange(_seed, 0, 15, i, 0, _hz * 10),
                _ => (_hz * 8) + RaidRng.HashRange(_seed, 0, 15, i, 0, _hz * 12),
            };

            int x = ClampCoord(owner.X + RaidRng.HashRange(_seed, 0, 16, i, -800, 801));
            int y = ClampCoord(owner.Y + RaidRng.HashRange(_seed, 0, 17, i, -800, 801));

            _entities[i] = new RaidEntity
            {
                Id = i,
                Kind = kind,
                OwnerId = ownerId,
                TargetId = targetId,
                X = x,
                Y = y,
                Vx = vx,
                Vy = vy,
                Value = value,
                RemainingTicks = active ? remainingTicks : 0,
                Tag = i & 7,
                Active = active,
            };
        }

        _entityAllocCursor = initialActive % _entities.Length;
    }

    private void StepMovementAndProjectiles(int tick)
    {
        for (int i = 0; i < _actors.Length; i++)
        {
            ref RaidActor actor = ref _actors[i];
            if (!actor.Alive)
            {
                continue;
            }

            if (actor.Cooldown > 0)
            {
                actor.Cooldown--;
            }

            if (actor.Mana < actor.MaxMana && (tick % Math.Max(1, _hz / 2)) == 0)
            {
                actor.Mana = Math.Min(actor.MaxMana, actor.Mana + 12);
            }

            int targetX;
            int targetY;
            if (actor.TargetId >= 0 && actor.TargetId < _actors.Length && _actors[actor.TargetId].Alive)
            {
                ref readonly RaidActor target = ref _actors[actor.TargetId];
                targetX = target.X;
                targetY = target.Y;
            }
            else
            {
                int patrolOffset = RaidRng.HashRange(_seed, tick / Math.Max(1, _hz), 21, i, -4096, 4097);
                targetX = ClampCoord((WorldSize / 2) + patrolOffset);
                targetY = ClampCoord((WorldSize / 2) - patrolOffset);
            }

            int dx = targetX - actor.X;
            int dy = targetY - actor.Y;
            int adx = dx < 0 ? -dx : dx;
            int ady = dy < 0 ? -dy : dy;
            int manhattan = adx + ady;

            if (manhattan > 240)
            {
                actor.Vx = (int)((long)dx * _actorSpeed / manhattan);
                actor.Vy = (int)((long)dy * _actorSpeed / manhattan);
            }
            else
            {
                actor.Vx = RaidRng.HashRange(_seed, tick, 22, i, -_actorSpeed / 2, (_actorSpeed / 2) + 1);
                actor.Vy = RaidRng.HashRange(_seed, tick, 23, i, -_actorSpeed / 2, (_actorSpeed / 2) + 1);
            }

            actor.X = ClampCoord(actor.X + actor.Vx);
            actor.Y = ClampCoord(actor.Y + actor.Vy);
        }

        for (int i = 0; i < _entities.Length; i++)
        {
            ref RaidEntity entity = ref _entities[i];
            if (!entity.Active || entity.Kind != RaidEntityKind.Projectile)
            {
                continue;
            }

            entity.X += entity.Vx;
            entity.Y += entity.Vy;
            entity.RemainingTicks--;

            if (entity.RemainingTicks <= 0
                || entity.X < 0
                || entity.X >= WorldSize
                || entity.Y < 0
                || entity.Y >= WorldSize)
            {
                entity.Active = false;
                entity.RemainingTicks = 0;
            }
        }
    }

    private void RebuildSpatialGrid()
    {
        Array.Clear(_cellCounts);

        for (int i = 0; i < _actors.Length; i++)
        {
            if (!_actors[i].Alive)
            {
                continue;
            }

            int cell = CellIndex(_actors[i].X, _actors[i].Y);
            _cellCounts[cell]++;
        }

        int running = 0;
        for (int c = 0; c < CellCount; c++)
        {
            _cellStarts[c] = running;
            _cellWriteOffsets[c] = running;
            running += _cellCounts[c];
        }

        _cellStarts[CellCount] = running;

        for (int i = 0; i < _actors.Length; i++)
        {
            if (!_actors[i].Alive)
            {
                continue;
            }

            int cell = CellIndex(_actors[i].X, _actors[i].Y);
            int writePos = _cellWriteOffsets[cell]++;
            _cellActors[writePos] = i;
        }
    }

    private void StepActions(int tick)
    {
        for (int i = 0; i < _actors.Length; i++)
        {
            ref RaidActor actor = ref _actors[i];
            if (!actor.Alive || actor.Cooldown > 0)
            {
                continue;
            }

            int targetId = actor.TargetId;
            if (targetId < 0 || targetId >= _actors.Length || !_actors[targetId].Alive)
            {
                actor.Cooldown = Math.Max(1, _actionCooldownBase / 2);
                continue;
            }

            if (actor.Role == RaidRole.Healer)
            {
                if (_actors[targetId].Faction == actor.Faction)
                {
                    int heal = actor.AttackPower + RaidRng.HashRange(_seed, tick, 31, i, 0, 35);
                    ApplyHealing(i, targetId, heal, RaidEventKind.Heal, tick);
                    actor.Threat += heal / 2;
                    if (actor.Mana >= 20)
                    {
                        actor.Mana -= 20;
                        SpawnEntity(
                            RaidEntityKind.StatusEffect,
                            i,
                            targetId,
                            _actors[targetId].X,
                            _actors[targetId].Y,
                            0,
                            0,
                            24 + (actor.AttackPower / 4),
                            Math.Max(4, _hz * 3),
                            1);
                    }
                }
            }
            else if (_actors[targetId].Faction != actor.Faction)
            {
                long distSq = DistanceSq(actor.X, actor.Y, _actors[targetId].X, _actors[targetId].Y);
                if (distSq <= MeleeRangeSq)
                {
                    int raw = actor.AttackPower + RaidRng.HashRange(_seed, tick, 32, i, 0, 40);
                    int crit = RaidRng.HashRange(_seed, tick, 33, i, 0, 100) < 15 ? (raw / 2) : 0;
                    int damage = Math.Max(8, raw + crit - _actors[targetId].Defense);
                    ApplyDamage(i, targetId, damage, RaidEventKind.MeleeHit, tick);
                    actor.Threat += actor.Role == RaidRole.Tank ? (damage * 2) : damage;

                    if (RaidRng.HashRange(_seed, tick, 34, i, 0, 100) < 25)
                    {
                        SpawnEntity(
                            RaidEntityKind.StatusEffect,
                            i,
                            targetId,
                            _actors[targetId].X,
                            _actors[targetId].Y,
                            0,
                            0,
                            -(18 + (actor.AttackPower / 5)),
                            Math.Max(4, _hz * 4),
                            2);
                    }
                }
                else
                {
                    int dx = _actors[targetId].X - actor.X;
                    int dy = _actors[targetId].Y - actor.Y;
                    int adx = dx < 0 ? -dx : dx;
                    int ady = dy < 0 ? -dy : dy;
                    int manhattan = Math.Max(1, adx + ady);
                    int vx = (int)((long)dx * _projectileSpeed / manhattan);
                    int vy = (int)((long)dy * _projectileSpeed / manhattan);
                    if (vx == 0 && vy == 0)
                    {
                        vx = _projectileSpeed;
                    }

                    SpawnEntity(
                        RaidEntityKind.Projectile,
                        i,
                        targetId,
                        actor.X,
                        actor.Y,
                        vx,
                        vy,
                        actor.AttackPower + 20,
                        Math.Max(4, _hz),
                        actor.Faction);
                    actor.Threat += actor.Role == RaidRole.Tank ? 40 : 20;
                }
            }

            actor.Cooldown = _actionCooldownBase + RaidRng.HashRange(_seed, tick, 35, i, 0, Math.Max(2, _actionCooldownBase));
        }
    }

    private void StepDeathsAndLootDrops(int tick)
    {
        for (int i = 0; i < _actors.Length; i++)
        {
            ref RaidActor actor = ref _actors[i];
            if (!actor.Alive || actor.Hp > 0)
            {
                continue;
            }

            int lastTargetId = actor.TargetId;
            actor.Alive = false;
            actor.Hp = 0;
            actor.Deaths++;
            actor.Threat = 0;
            actor.TargetId = -1;
            _totalKills++;

            EmitEvent(tick, RaidEventKind.Death, i, lastTargetId, actor.MaxHp);

            int lootValue = 60 + RaidRng.HashRange(_seed, tick, 41, i, 0, 240);
            SpawnEntity(
                RaidEntityKind.LootDrop,
                i,
                -1,
                actor.X,
                actor.Y,
                0,
                0,
                lootValue,
                Math.Max(8, _hz * 10),
                lootValue / 60);
        }
    }

    private void StepDeathAndRespawnWave(int tick)
    {
        for (int i = 0; i < _actors.Length; i++)
        {
            ref RaidActor actor = ref _actors[i];
            if (actor.Alive && (RaidRng.HashRange(_seed, tick, 51, i, 0, 100) < 20 || actor.Hp < (actor.MaxHp / 3)))
            {
                int lethal = actor.Hp;
                actor.Hp = 0;
                _totalDamage += lethal;
                EmitEvent(tick, RaidEventKind.RaidBurst, -1, i, lethal);
            }
        }

        StepDeathsAndLootDrops(tick);

        for (int i = 0; i < _actors.Length; i++)
        {
            ref RaidActor actor = ref _actors[i];
            if (actor.Alive)
            {
                continue;
            }

            int spawnX = ClampCoord(4096 + RaidRng.HashRange(_seed, tick, 52, i, 0, WorldSize - 8192));
            int spawnY = ClampCoord(4096 + RaidRng.HashRange(_seed, tick, 53, i, 0, WorldSize - 8192));
            actor.Alive = true;
            actor.Hp = actor.MaxHp;
            actor.Mana = actor.MaxMana;
            actor.X = spawnX;
            actor.Y = spawnY;
            actor.Vx = 0;
            actor.Vy = 0;
            actor.Threat = 25;
            actor.TargetId = -1;
            actor.Cooldown = RaidRng.HashRange(_seed, tick, 54, i, 0, _actionCooldownBase + 1);
            _totalRespawns++;

            EmitEvent(tick, RaidEventKind.Respawn, i, i, actor.MaxHp);
        }
    }

    private void ResolveProjectileHit(int entityIdx, int hitActorId, int tick)
    {
        ref RaidEntity entity = ref _entities[entityIdx];
        int ownerId = entity.OwnerId;
        int raw = entity.Value + RaidRng.HashRange(_seed, tick, 61, entityIdx, 0, 30);
        int crit = RaidRng.HashRange(_seed, tick, 62, entityIdx, 0, 100) < 12 ? (raw / 2) : 0;
        int damage = Math.Max(6, raw + crit - _actors[hitActorId].Defense);

        ApplyDamage(ownerId, hitActorId, damage, RaidEventKind.ProjectileHit, tick);
        if (ownerId >= 0 && ownerId < _actors.Length && _actors[ownerId].Alive)
        {
            _actors[ownerId].Threat += _actors[ownerId].Role == RaidRole.Tank ? (damage * 2) : damage;
        }

        entity.Active = false;
        entity.RemainingTicks = 0;
    }

    private void ApplyStatusEffectTick(int entityIdx, int tick)
    {
        ref RaidEntity entity = ref _entities[entityIdx];
        entity.RemainingTicks--;
        int targetId = entity.TargetId;
        if (entity.RemainingTicks <= 0 || targetId < 0 || targetId >= _actors.Length || !_actors[targetId].Alive)
        {
            entity.Active = false;
            entity.RemainingTicks = 0;
            return;
        }

        if (((tick + entity.Id) % _effectTickInterval) != 0)
        {
            return;
        }

        if (entity.Value >= 0)
        {
            ApplyHealing(entity.OwnerId, targetId, entity.Value, RaidEventKind.StatusHot, tick);
        }
        else
        {
            ApplyDamage(entity.OwnerId, targetId, -entity.Value, RaidEventKind.StatusDot, tick);
        }
    }

    private void ApplyHazardHit(int entityIdx, int actorId, int tick)
    {
        ref readonly RaidEntity entity = ref _entities[entityIdx];
        int damage = Math.Max(5, entity.Value - (_actors[actorId].Defense / 2));
        ApplyDamage(entity.OwnerId, actorId, damage, RaidEventKind.HazardHit, tick);
    }

    private void ApplyBurstStrike(int targetId, int rank, int tick)
    {
        ref RaidActor target = ref _actors[targetId];
        if (!target.Alive)
        {
            return;
        }

        int damage = Math.Max(40, (target.MaxHp / 4) - (target.Defense * 2) + ((rank & 3) * 15));
        ApplyDamage(-1, targetId, damage, RaidEventKind.RaidBurst, tick);

        SpawnEntity(
            RaidEntityKind.StatusEffect,
            -1,
            targetId,
            target.X,
            target.Y,
            0,
            0,
            -35,
            Math.Max(4, _hz * 5),
            5);

        if ((rank & 3) == 0)
        {
            SpawnEntity(
                RaidEntityKind.Hazard,
                -1,
                -1,
                target.X,
                target.Y,
                0,
                0,
                55,
                Math.Max(4, _hz * 4),
                6);
        }
    }

    private void ApplyBurstEmergencyHeal(int targetId, int tick)
    {
        ref RaidActor target = ref _actors[targetId];
        if (!target.Alive || target.Hp >= target.MaxHp)
        {
            return;
        }

        int heal = Math.Max(50, target.MaxHp / 5);
        ApplyHealing(-1, targetId, heal, RaidEventKind.Heal, tick);
    }

    private void ResolveLootPickup(int entityIdx, int actorId, int tick)
    {
        ref RaidEntity entity = ref _entities[entityIdx];
        ref RaidActor actor = ref _actors[actorId];
        int value = entity.Value;

        actor.LootScore += value;
        if ((actor.LootScore & 255) < value)
        {
            actor.AttackPower += 1;
        }

        _totalLootValue += value;
        EmitEvent(tick, RaidEventKind.LootPickup, actorId, entity.OwnerId, value);

        entity.Active = false;
        entity.RemainingTicks = 0;
    }

    private void ApplyDamage(int sourceId, int targetId, int damage, RaidEventKind kind, int tick)
    {
        ref RaidActor target = ref _actors[targetId];
        if (!target.Alive || target.Hp == 0 || damage <= 0)
        {
            return;
        }

        int applied = damage > target.Hp ? target.Hp : damage;
        target.Hp -= applied;
        _totalDamage += applied;
        if (target.Hp == 0 && sourceId >= 0 && sourceId < _actors.Length)
        {
            _actors[sourceId].Kills++;
        }

        EmitEvent(tick, kind, sourceId, targetId, applied);
    }

    private void ApplyHealing(int sourceId, int targetId, int heal, RaidEventKind kind, int tick)
    {
        ref RaidActor target = ref _actors[targetId];
        if (!target.Alive || target.Hp == 0 || heal <= 0 || target.Hp >= target.MaxHp)
        {
            return;
        }

        int missing = target.MaxHp - target.Hp;
        int applied = heal > missing ? missing : heal;
        target.Hp += applied;
        _totalHealing += applied;
        EmitEvent(tick, kind, sourceId, targetId, applied);
    }

    private void DecayActorThreat()
    {
        for (int i = 0; i < _actors.Length; i++)
        {
            if (_actors[i].Alive)
            {
                _actors[i].Threat = (_actors[i].Threat * 63) / 64;
            }
        }
    }

    private void SpawnEntity(
        RaidEntityKind kind,
        int ownerId,
        int targetId,
        int x,
        int y,
        int vx,
        int vy,
        int value,
        int remainingTicks,
        int tag)
    {
        int count = _entities.Length;
        int cursor = _entityAllocCursor;
        for (int probe = 0; probe < count; probe++)
        {
            int idx = cursor + probe;
            if (idx >= count)
            {
                idx -= count;
            }

            if (!_entities[idx].Active)
            {
                _entities[idx] = new RaidEntity
                {
                    Id = idx,
                    Kind = kind,
                    OwnerId = ownerId,
                    TargetId = targetId,
                    X = x,
                    Y = y,
                    Vx = vx,
                    Vy = vy,
                    Value = value,
                    RemainingTicks = remainingTicks,
                    Tag = tag,
                    Active = true,
                };
                _entityAllocCursor = (idx + 1) % count;
                return;
            }
        }

        throw new InvalidOperationException($"Raid entity capacity {count} exhausted spawning {kind}. Increase --entities.");
    }

    private void EmitEvent(int tick, RaidEventKind kind, int sourceId, int targetId, int amount)
    {
        if (_tickEventCount >= _tickEvents.Length)
        {
            Array.Resize(ref _tickEvents, _tickEvents.Length * 2);
        }

        int seq = _tickEventCount++;
        _tickEvents[seq] = new RaidCombatEvent(tick, kind, sourceId, targetId, amount, seq);
    }

    private ulong FinalizeTickDigest(int tick, ulong combatLogDigest)
    {
        if (_feed is not null)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            combatLogDigest = _feed.Advance(_tickEvents.AsSpan(0, _tickEventCount), combatLogDigest);
            ScriptBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        ulong digest = _rollingDigest;
        digest = RaidRng.Fold(digest, tick);
        digest = RaidRng.Fold(digest, _tickEventCount);
        digest = RaidRng.Fold(digest, combatLogDigest);
        digest = RaidRng.Fold(digest, _totalDamage);
        digest = RaidRng.Fold(digest, _totalHealing);
        digest = RaidRng.Fold(digest, _totalKills);
        digest = RaidRng.Fold(digest, _totalRespawns);
        digest = RaidRng.Fold(digest, _totalLootValue);

        for (int p = 0; p < _partyCount; p++)
        {
            ref readonly RaidPartySummary s = ref _partySummaries[p];
            digest = RaidRng.Fold(digest, s.AliveCount);
            digest = RaidRng.Fold(digest, s.TopThreatActorId);
            digest = RaidRng.Fold(digest, s.TopThreatSum);
        }

        _rollingDigest = digest;
        return digest;
    }

    private ulong RecordCombatLogEvent(ulong logDigest, in RaidCombatEvent ev)
    {
        _combatLog[_combatLogCursor] = ev;
        _combatLogCursor++;
        if (_combatLogCursor >= _combatLog.Length)
        {
            _combatLogCursor = 0;
        }

        logDigest = RaidRng.Fold(logDigest, (int)ev.Kind);
        logDigest = RaidRng.Fold(logDigest, ev.SourceId);
        logDigest = RaidRng.Fold(logDigest, ev.TargetId);
        logDigest = RaidRng.Fold(logDigest, ev.Amount);
        return logDigest;
    }

    private int GatherNeighbors(int cellX, int cellY, int[] destination, int radius = 1)
    {
        int minX = Math.Max(0, cellX - radius);
        int maxX = Math.Min(GridDim - 1, cellX + radius);
        int minY = Math.Max(0, cellY - radius);
        int maxY = Math.Min(GridDim - 1, cellY + radius);

        int count = 0;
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
                    destination[count++] = _cellActors[idx];
                }
            }
        }

        return count;
    }

    private static bool TryScoreTarget(in RaidActor actor, in RaidActor candidate, out long score)
    {
        if (!candidate.Alive)
        {
            score = 0;
            return false;
        }

        long distSq = DistanceSq(actor.X, actor.Y, candidate.X, candidate.Y);
        if (actor.Role == RaidRole.Healer)
        {
            if (candidate.Id == actor.Id
                || candidate.Faction != actor.Faction
                || candidate.Hp >= candidate.MaxHp
                || distSq > HealRangeSq)
            {
                score = 0;
                return false;
            }

            long hpPermille = ((long)candidate.Hp * 1000L) / candidate.MaxHp;
            long partyPenalty = candidate.PartyId == actor.PartyId ? 0L : 250L;
            score = hpPermille + partyPenalty + (distSq >> 14);
            return true;
        }

        if (candidate.Faction == actor.Faction || distSq > AggroRangeSq)
        {
            score = 0;
            return false;
        }

        score = (distSq >> 10) - (candidate.Threat >> 2) + (((long)candidate.Hp * 100L) / candidate.MaxHp);
        return true;
    }

    private static int CompareCombatEventDesc(in RaidCombatEvent a, in RaidCombatEvent b)
    {
        int cmp = b.Amount.CompareTo(a.Amount);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = ((int)a.Kind).CompareTo((int)b.Kind);
        if (cmp != 0)
        {
            return cmp;
        }

        return a.Sequence.CompareTo(b.Sequence);
    }

    private static long DistanceSq(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (dx * dx) + (dy * dy);
    }

    private static int CellIndex(int x, int y)
    {
        int cx = x >> CellShift;
        int cy = y >> CellShift;
        return (cy * GridDim) + cx;
    }

    private static int ClampCoord(int value)
    {
        if (value < 0)
        {
            return 0;
        }

        if (value >= WorldSize)
        {
            return WorldSize - 1;
        }

        return value;
    }
}
