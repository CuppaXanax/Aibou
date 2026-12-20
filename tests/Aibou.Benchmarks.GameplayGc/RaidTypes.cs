namespace Aibou.Benchmarks.GameplayGc;

internal enum RaidMode
{
    Linq,
    ZLinq,
    Loop,
}

internal enum RaidRole
{
    Tank = 0,
    Healer = 1,
    Dps = 2,
}

internal enum RaidEntityKind
{
    Projectile = 0,
    StatusEffect = 1,
    Hazard = 2,
    LootDrop = 3,
}

internal enum RaidEventKind
{
    MeleeHit = 0,
    ProjectileHit = 1,
    Heal = 2,
    StatusDot = 3,
    StatusHot = 4,
    HazardHit = 5,
    RaidBurst = 6,
    Death = 7,
    LootPickup = 8,
    Respawn = 9,
}

internal struct RaidActor
{
    public int Id;
    public int Faction;
    public int PartyId;
    public RaidRole Role;
    public int X;
    public int Y;
    public int Vx;
    public int Vy;
    public int Hp;
    public int MaxHp;
    public int Mana;
    public int MaxMana;
    public int Cooldown;
    public int TargetId;
    public int Threat;
    public int AttackPower;
    public int Defense;
    public int LootScore;
    public int Kills;
    public int Deaths;
    public bool Alive;
}

internal struct RaidEntity
{
    public int Id;
    public RaidEntityKind Kind;
    public int OwnerId;
    public int TargetId;
    public int X;
    public int Y;
    public int Vx;
    public int Vy;
    public int Value;
    public int RemainingTicks;
    public int Tag;
    public bool Active;
}

internal readonly struct RaidCombatEvent(int tick, RaidEventKind kind, int sourceId, int targetId, int amount, int sequence)
{
    public readonly int Tick = tick;
    public readonly RaidEventKind Kind = kind;
    public readonly int SourceId = sourceId;
    public readonly int TargetId = targetId;
    public readonly int Amount = amount;
    public readonly int Sequence = sequence;
}

internal readonly struct RaidPartySummary(int aliveCount, long totalHp, int lowestHpActorId, int topThreatActorId, long topThreatSum)
{
    public readonly int AliveCount = aliveCount;
    public readonly long TotalHp = totalHp;
    public readonly int LowestHpActorId = lowestHpActorId;
    public readonly int TopThreatActorId = topThreatActorId;
    public readonly long TopThreatSum = topThreatSum;

    public static RaidPartySummary Empty => new(0, 0, -1, -1, 0);
}

internal readonly struct RaidTargetCandidate(int actorId, long score, bool valid)
{
    public readonly int ActorId = actorId;
    public readonly long Score = score;
    public readonly bool Valid = valid;
}

internal static class RaidRng
{
    public static ulong Mix64(ulong x)
    {
        x ^= x >> 30;
        x *= 0xBF58476D1CE4E5B9UL;
        x ^= x >> 27;
        x *= 0x94D049BB133111EBUL;
        x ^= x >> 31;
        return x;
    }

    public static ulong Fold(ulong hash, ulong value)
    {
        return Mix64(hash ^ (value + 0x9E3779B97F4A7C15UL));
    }

    public static ulong Fold(ulong hash, long value)
    {
        return Fold(hash, unchecked((ulong)value));
    }

    public static ulong Fold(ulong hash, int value)
    {
        return Fold(hash, unchecked((ulong)(uint)value));
    }

    public static int Hash32(int seed, int tick, int stream, int id)
    {
        ulong h = unchecked((ulong)(uint)seed);
        h = Fold(h, tick);
        h = Fold(h, stream);
        h = Fold(h, id);
        return unchecked((int)(h & 0x7FFFFFFFUL));
    }

    public static int HashRange(int seed, int tick, int stream, int id, int minInclusive, int maxExclusive)
    {
        int span = maxExclusive - minInclusive;
        if (span <= 1)
        {
            return minInclusive;
        }

        int raw = Hash32(seed, tick, stream, id);
        return minInclusive + (raw % span);
    }
}
