using System;
using System.Runtime.CompilerServices;

namespace MusicalChairs
{

internal delegate void ParallelRange(int count, Action<int, int> body);

internal sealed class Simulation
{
    private const int RoundLength = 32;
    private const int ReplayExorcismPeriod = 64;
    private const int Searching = 0;
    private const int Seated = 1;
    private const int Ghost = 2;
    private const int Possessing = 3;
    private const ulong FnvOffset = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    internal readonly ulong[] EntitySerials;
    private readonly int _version;
    private readonly int _count;
    private readonly int[] _x, _y, _vx, _vy, _speed, _boldness, _loyalty;
    private readonly int[] _preferred, _partner, _state, _target, _possessUntil, _possessedBy;
    private readonly int[] _chairX, _chairY, _chairVx, _chairVy, _occupant, _reservedBy;
    private readonly int[] _hauntedBy, _active, _reserveUntil;
    private readonly int[] _nextX, _nextY, _nextVx, _nextVy, _hauntChair, _possessionVictim;
    private readonly int[] _candidateChairA, _candidateChairB, _candidatePartnerTarget, _candidatePartnerSeated;
    private readonly long[] _candidateScoreA, _candidateScoreB;
    private readonly ParallelRange _parallelRange;
    private readonly Action<int, int> _moveChairsRange;
    private readonly Action<int, int> _prepareParticipantMovementRange;
    private readonly Action<int, int> _prepareHauntingRange;
    private int _tick;
    private ulong _rngState;

    internal Simulation(int count, int version, ulong seed, ParallelRange? parallelRange = null)
    {
        _count = count;
        _version = version;
        _rngState = seed;
        _parallelRange = parallelRange ?? RunSequential;
        _moveChairsRange = MoveChairsRange;
        _prepareParticipantMovementRange = PrepareParticipantMovementRange;
        _prepareHauntingRange = PrepareHauntingRange;
        EntitySerials = new ulong[count];
        _x = new int[count]; _y = new int[count]; _vx = new int[count]; _vy = new int[count];
        _speed = new int[count]; _boldness = new int[count]; _loyalty = new int[count];
        _preferred = new int[count]; _partner = new int[count]; _state = new int[count];
        _target = new int[count]; _possessUntil = new int[count]; _possessedBy = new int[count];
        _chairX = new int[count]; _chairY = new int[count]; _chairVx = new int[count];
        _chairVy = new int[count]; _occupant = new int[count]; _reservedBy = new int[count];
        _hauntedBy = new int[count]; _active = new int[count]; _reserveUntil = new int[count];
        _nextX = new int[count]; _nextY = new int[count];
        _nextVx = new int[count]; _nextVy = new int[count];
        _hauntChair = new int[count]; _possessionVictim = new int[count];
        _candidateChairA = new int[count]; _candidateChairB = new int[count];
        _candidatePartnerTarget = new int[count]; _candidatePartnerSeated = new int[count];
        _candidateScoreA = new long[count]; _candidateScoreB = new long[count];

        for (int i = 0; i < count; i++)
        {
            _chairX[i] = (int)(NextRandom() % 4096);
            _chairY[i] = (int)(NextRandom() % 4096);
            _chairVx[i] = (int)(NextRandom() % 7) - 3;
            _chairVy[i] = (int)(NextRandom() % 7) - 3;
            _occupant[i] = -1;
            _reservedBy[i] = -1;
            _hauntedBy[i] = -1;
            _active[i] = 1;
        }
        for (int i = 0; i < count; i++)
        {
            _x[i] = (int)(NextRandom() % 4096);
            _y[i] = (int)(NextRandom() % 4096);
            _vx[i] = (int)(NextRandom() % 7) - 3;
            _vy[i] = (int)(NextRandom() % 7) - 3;
            _speed[i] = (int)(NextRandom() % 8) + 1;
            _boldness[i] = (int)(NextRandom() % 256);
            _loyalty[i] = (int)(NextRandom() % 256);
            _preferred[i] = (int)(NextRandom() % (ulong)count);
            _partner[i] = i ^ 1;
            _state[i] = Searching;
            _target[i] = -1;
            _possessUntil[i] = 0;
            _possessedBy[i] = -1;
        }
    }

    internal void Tick()
    {
        PrepareTick();
        ProcessTick();
    }

    internal void PrepareTick()
    {
        int tick = _tick;
        if (tick % RoundLength == 0)
        {
            ResetRound(tick % ReplayExorcismPeriod == 0);
        }
        if (_version >= 2)
        {
            ExpireReservations(tick);
            ResolveReservations(tick);
        }
    }

    internal void ProcessTick()
    {
        int tick = _tick;
        if (_version >= 4)
        {
            _parallelRange(_count, _moveChairsRange);
        }
        _parallelRange(_count, _prepareParticipantMovementRange);
        Span<int> stateById = _state, targetById = _target, possessedBy = _possessedBy;
        ReadOnlySpan<int> possessUntil = _possessUntil;
        Span<int> x = _x, y = _y, vx = _vx, vy = _vy;
        ReadOnlySpan<int> nextX = _nextX, nextY = _nextY, nextVx = _nextVx, nextVy = _nextVy;
        for (int i = 0; i < _count; i++)
        {
            int state = stateById[i];
            if (state == Possessing && possessUntil[i] <= tick)
            {
                stateById[i] = Searching;
                targetById[i] = -1;
                possessedBy[i] = -1;
                state = Searching;
            }
            if (state == Searching || state == Possessing)
            {
                x[i] = nextX[i]; y[i] = nextY[i];
                vx[i] = nextVx[i]; vy[i] = nextVy[i];
                TrySeat(i, tick);
            }
            else if (state == Seated && _version >= 3)
            {
                TrySeat(i, tick);
            }
        }

        if (tick % RoundLength == RoundLength - 1)
        {
            if (_version >= 6)
            {
                for (int i = 0; i < _count; i++)
                {
                    if (stateById[i] == Searching)
                    {
                        stateById[i] = Ghost;
                        targetById[i] = -1;
                    }
                }
            }
        }
        if (_version >= 6)
        {
            _parallelRange(_count, _prepareHauntingRange);
            ApplyHaunting(tick);
        }
        _tick = tick + 1;
    }

    private static void RunSequential(int count, Action<int, int> body) => body(0, count);

    private void ResetRound(bool exorcise)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_state[i] == Seated || (exorcise && _state[i] == Ghost) || _state[i] == Possessing)
            {
                _state[i] = Searching;
                _possessUntil[i] = 0;
                _possessedBy[i] = -1;
            }
            _target[i] = -1;
        }
        for (int i = 0; i < _count; i++)
        {
            _occupant[i] = -1;
            _reservedBy[i] = -1;
            _hauntedBy[i] = -1;
            _reserveUntil[i] = 0;
        }
    }

    private void MoveChairsRange(int start, int end)
    {
        Span<int> chairX = _chairX;
        Span<int> chairY = _chairY;
        Span<int> chairVx = _chairVx;
        Span<int> chairVy = _chairVy;
        ReadOnlySpan<int> active = _active;
        for (int i = start; i < end; i++)
        {
            if (active[i] == 0)
            {
                continue;
            }
            MoveAxis(ref chairX[i], ref chairVx[i]);
            MoveAxis(ref chairY[i], ref chairVy[i]);
        }
    }

    private void PrepareParticipantMovementRange(int start, int end)
    {
        ReadOnlySpan<int> x = _x, y = _y, vx = _vx, vy = _vy, speed = _speed;
        ReadOnlySpan<int> state = _state, preferred = _preferred, boldness = _boldness;
        ReadOnlySpan<int> partner = _partner, target = _target;
        Span<int> nextX = _nextX, nextY = _nextY, nextVx = _nextVx, nextVy = _nextVy;
        Span<int> chairA = _candidateChairA, chairB = _candidateChairB;
        Span<int> partnerTarget = _candidatePartnerTarget, partnerSeatedSnapshot = _candidatePartnerSeated;
        Span<long> scoreA = _candidateScoreA, scoreB = _candidateScoreB;
        for (int i = start; i < end; i++)
        {
            nextX[i] = x[i]; nextY[i] = y[i];
            nextVx[i] = vx[i]; nextVy[i] = vy[i];
            MoveAxis(ref nextX[i], ref nextVx[i], speed[i]);
            MoveAxis(ref nextY[i], ref nextVy[i], speed[i]);

            int partnerId = partner[i];
            bool partnerSeated = _version >= 3 && state[partnerId] == Seated;
            int partnerChair = partnerSeated ? target[partnerId] : -1;
            int candidateStart = (preferred[i] +
                (int)(((long)_tick * speed[i] + boldness[i]) % _count)) % _count;
            int firstChair = candidateStart;
            if (partnerSeated)
            {
                int adjacent = partnerChair + ((i & 1) == 0 ? -1 : 1);
                if (adjacent >= 0 && adjacent < _count)
                {
                    firstChair = adjacent;
                }
            }
            int secondChair = (candidateStart + 1) % _count;
            chairA[i] = firstChair;
            chairB[i] = secondChair;
            partnerTarget[i] = partnerChair;
            partnerSeatedSnapshot[i] = partnerSeated ? 1 : 0;
            scoreA[i] = CandidateScore(i, firstChair, partnerChair, partnerSeated);
            scoreB[i] = CandidateScore(i, secondChair, partnerChair, partnerSeated);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void MoveAxis(ref int position, ref int velocity, int scale = 1)
    {
        int next = position + velocity * scale;
        if (next < 0)
        {
            position = 0;
            velocity = -velocity;
        }
        else if (next > 4095)
        {
            position = 4095;
            velocity = -velocity;
        }
        else
        {
            position = next;
        }
    }

    private void ResolveReservations(int tick)
    {
        for (int i = 0; i < _count; i++)
        {
            int chair = _target[i];
            if (_state[i] != Searching || chair < 0)
            {
                continue;
            }

            if (_reservedBy[chair] == i && tick <= _reserveUntil[chair] &&
                _occupant[chair] < 0 && _active[chair] != 0)
            {
                _occupant[chair] = i;
                _reservedBy[chair] = -1;
                _target[i] = chair;
                _state[i] = Seated;
            }
            else if (_reservedBy[chair] == i && tick > _reserveUntil[chair])
            {
                _reservedBy[chair] = -1;
                _target[i] = -1;
            }
        }
    }

    private void ExpireReservations(int tick)
    {
        for (int chair = 0; chair < _count; chair++)
        {
            int owner = _reservedBy[chair];
            if (owner < 0 || (tick <= _reserveUntil[chair] &&
                _state[owner] == Searching && _target[owner] == chair))
            {
                continue;
            }
            _reservedBy[chair] = -1;
            if (_target[owner] == chair)
            {
                _target[owner] = -1;
            }
        }
    }

    private void TrySeat(int person, int tick)
    {
        Span<int> state = _state, target = _target, occupant = _occupant;
        Span<int> reservedBy = _reservedBy, reserveUntil = _reserveUntil;
        ReadOnlySpan<int> partner = _partner, loyalty = _loyalty, preferred = _preferred;
        ReadOnlySpan<int> speed = _speed, boldness = _boldness, active = _active, hauntedBy = _hauntedBy;
        ReadOnlySpan<int> candidatePartnerTarget = _candidatePartnerTarget;
        ReadOnlySpan<int> candidatePartnerSeated = _candidatePartnerSeated;
        ReadOnlySpan<int> candidateChairA = _candidateChairA, candidateChairB = _candidateChairB;
        ReadOnlySpan<long> candidateScoreA = _candidateScoreA, candidateScoreB = _candidateScoreB;
        if (_version >= 3 && state[person] == Seated)
        {
            int partnerId = partner[person];
            if (person < partnerId && state[partnerId] == Seated &&
                Math.Abs(target[person] - target[partnerId]) != 1 &&
                loyalty[person] > 192 && (tick & 7) == 0)
            {
                occupant[target[person]] = -1;
                state[person] = Searching;
                target[person] = -1;
            }
        }
        if (_version >= 2 && target[person] >= 0)
        {
            return;
        }
        if (state[person] != Searching && state[person] != Possessing)
        {
            return;
        }

        int partnerIndex = partner[person];
        bool partnerSeated = _version >= 3 && state[partnerIndex] == Seated;
        bool usePreparedScore = partnerSeated == (candidatePartnerSeated[person] != 0) &&
            (!partnerSeated || candidatePartnerTarget[person] == target[partnerIndex]);
        int bestChair = -1;
        long bestScore = long.MinValue;
        for (int option = 0; option < 2; option++)
        {
            int chair;
            long score;
            if (usePreparedScore)
            {
                chair = option == 0 ? candidateChairA[person] : candidateChairB[person];
                score = option == 0 ? candidateScoreA[person] : candidateScoreB[person];
            }
            else
            {
                int start = (preferred[person] +
                    (int)(((long)tick * speed[person] + boldness[person]) % _count)) % _count;
                chair = (start + option) % _count;
                if (partnerSeated && option == 0)
                {
                    int adjacent = target[partnerIndex] + ((person & 1) == 0 ? -1 : 1);
                    if (adjacent >= 0 && adjacent < _count)
                    {
                        chair = adjacent;
                    }
                }
                score = CandidateScore(person, chair, target[partnerIndex], partnerSeated);
            }
            if (score > bestScore)
            {
                bestScore = score;
                bestChair = chair;
            }
        }

        for (int option = 0; option < 2; option++)
        {
            int chair = option == 0 ? bestChair : (bestChair + 1) % _count;
            if (chair < 0 || active[chair] == 0)
            {
                continue;
            }
            int ghost = hauntedBy[chair];
            if (_version >= 6 && ghost >= 0 && boldness[person] < boldness[ghost])
            {
                continue;
            }
            int chairOccupant = occupant[chair];
            if (chairOccupant >= 0)
            {
                if (_version < 5 || boldness[person] <= boldness[chairOccupant])
                {
                    continue;
                }
                state[chairOccupant] = Searching;
                target[chairOccupant] = -1;
                occupant[chair] = -1;
            }
            if (_version >= 2)
            {
                if (reservedBy[chair] >= 0 && reservedBy[chair] != person)
                {
                    continue;
                }
                reservedBy[chair] = person;
                reserveUntil[chair] = tick + 1;
                target[person] = chair;
                return;
            }
            occupant[chair] = person;
            state[person] = Seated;
            target[person] = chair;
            return;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long CandidateScore(int person, int chair, int partnerChair, bool partnerSeated)
    {
        ReadOnlySpan<int> preferred = _preferred;
        long score = chair == preferred[person] ? 100 : 0;
        if (!partnerSeated)
        {
            return score;
        }
        ReadOnlySpan<int> chairX = _chairX, chairY = _chairY, loyalty = _loyalty;
        int chairDistance = Math.Abs(chair - partnerChair);
        int spatialDistance = Math.Abs(chairX[chair] - chairX[partnerChair]) +
                              Math.Abs(chairY[chair] - chairY[partnerChair]);
        score += chairDistance == 1 ? 2048 : 512 / (1 + chairDistance);
        score += 256 / (1 + spatialDistance);
        score += loyalty[person] / 32;
        return score;
    }

    private void PrepareHauntingRange(int start, int end)
    {
        ReadOnlySpan<int> preferred = _preferred;
        Span<int> hauntChair = _hauntChair, possessionVictim = _possessionVictim;
        for (int ghost = start; ghost < end; ghost++)
        {
            int tick = _tick;
            hauntChair[ghost] = (preferred[ghost] + tick * 31 + ghost * 17) % _count;
            possessionVictim[ghost] = (int)(((long)ghost * 48271 + (long)tick * 69621 + preferred[ghost]) % _count);
        }
    }

    private void ApplyHaunting(int tick)
    {
        for (int ghost = 0; ghost < _count; ghost++)
        {
            if (_state[ghost] != Ghost)
            {
                continue;
            }
            int chair = _hauntChair[ghost];
            if (_hauntedBy[chair] < 0)
            {
                _hauntedBy[chair] = ghost;
            }
            if (_version < 7 || (ghost + tick) % 7 != 0)
            {
                continue;
            }
            int victim = _possessionVictim[ghost];
            if (_state[victim] == Ghost || _state[victim] == Possessing)
            {
                continue;
            }
            int occupiedChair = _target[victim];
            if (occupiedChair >= 0 && _occupant[occupiedChair] == victim)
            {
                _occupant[occupiedChair] = -1;
            }
            _state[victim] = Possessing;
            _target[victim] = -1;
            _possessUntil[victim] = tick + 1 + (_speed[ghost] & 3);
            _possessedBy[victim] = ghost;
        }
    }

    private ulong NextRandom()
    {
        _rngState += 0x9E3779B97F4A7C15UL;
        ulong value = _rngState;
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
        return value ^ (value >> 31);
    }

    internal ulong Digest()
    {
        ulong hash = FnvOffset;
        AddInt(ref hash, _version);
        AddInt(ref hash, _tick);
        AddLong(ref hash, _rngState);
        ReadOnlySpan<int> x = _x, y = _y, vx = _vx, vy = _vy, speed = _speed;
        ReadOnlySpan<int> boldness = _boldness, loyalty = _loyalty, preferred = _preferred;
        ReadOnlySpan<int> partner = _partner, state = _state, target = _target;
        ReadOnlySpan<int> possessUntil = _possessUntil, possessedBy = _possessedBy;
        for (int i = 0; i < _count; i++)
        {
            AddInt(ref hash, x[i]); AddInt(ref hash, y[i]);
            AddInt(ref hash, vx[i]); AddInt(ref hash, vy[i]);
            AddInt(ref hash, speed[i]); AddInt(ref hash, boldness[i]);
            AddInt(ref hash, loyalty[i]); AddInt(ref hash, preferred[i]);
            AddInt(ref hash, partner[i]); AddInt(ref hash, state[i]);
            AddInt(ref hash, target[i]); AddInt(ref hash, possessUntil[i]);
            AddInt(ref hash, possessedBy[i]);
        }
        ReadOnlySpan<int> chairX = _chairX, chairY = _chairY, chairVx = _chairVx, chairVy = _chairVy;
        ReadOnlySpan<int> occupant = _occupant, reservedBy = _reservedBy, hauntedBy = _hauntedBy;
        ReadOnlySpan<int> active = _active, reserveUntil = _reserveUntil;
        for (int i = 0; i < _count; i++)
        {
            AddInt(ref hash, chairX[i]); AddInt(ref hash, chairY[i]);
            AddInt(ref hash, chairVx[i]); AddInt(ref hash, chairVy[i]);
            AddInt(ref hash, occupant[i]); AddInt(ref hash, reservedBy[i]);
            AddInt(ref hash, hauntedBy[i]); AddInt(ref hash, active[i]);
            AddInt(ref hash, reserveUntil[i]);
        }
        return hash;
    }

    internal Snapshot Capture() => new Snapshot(this);

    internal void Restore(Snapshot snapshot)
    {
        snapshot.Restore(this);
    }

    private static void AddInt(ref ulong hash, int value)
    {
        uint bits = unchecked((uint)value);
        hash = (hash ^ (byte)bits) * FnvPrime;
        hash = (hash ^ (byte)(bits >> 8)) * FnvPrime;
        hash = (hash ^ (byte)(bits >> 16)) * FnvPrime;
        hash = (hash ^ (byte)(bits >> 24)) * FnvPrime;
    }

    private static void AddLong(ref ulong hash, ulong value)
    {
        for (int i = 0; i < 8; i++)
        {
            hash = (hash ^ (byte)value) * FnvPrime;
            value >>= 8;
        }
    }

    internal sealed class Snapshot
    {
        private readonly int _tick;
        private readonly ulong _rng;
        private readonly int[][] _arrays;

        internal Snapshot(Simulation simulation)
        {
            _tick = simulation._tick;
            _rng = simulation._rngState;
            _arrays = new int[][]
            {
                (int[])simulation._x.Clone(), (int[])simulation._y.Clone(),
                (int[])simulation._vx.Clone(), (int[])simulation._vy.Clone(),
                (int[])simulation._speed.Clone(), (int[])simulation._boldness.Clone(),
                (int[])simulation._loyalty.Clone(), (int[])simulation._preferred.Clone(),
                (int[])simulation._partner.Clone(), (int[])simulation._state.Clone(),
                (int[])simulation._target.Clone(), (int[])simulation._possessUntil.Clone(),
                (int[])simulation._possessedBy.Clone(), (int[])simulation._chairX.Clone(),
                (int[])simulation._chairY.Clone(), (int[])simulation._chairVx.Clone(),
                (int[])simulation._chairVy.Clone(), (int[])simulation._occupant.Clone(),
                (int[])simulation._reservedBy.Clone(), (int[])simulation._hauntedBy.Clone(),
                (int[])simulation._active.Clone(), (int[])simulation._reserveUntil.Clone()
            };
        }

        internal void Restore(Simulation simulation)
        {
            simulation._tick = _tick;
            simulation._rngState = _rng;
            Array.Copy(_arrays[0], simulation._x, simulation._count);
            Array.Copy(_arrays[1], simulation._y, simulation._count);
            Array.Copy(_arrays[2], simulation._vx, simulation._count);
            Array.Copy(_arrays[3], simulation._vy, simulation._count);
            Array.Copy(_arrays[4], simulation._speed, simulation._count);
            Array.Copy(_arrays[5], simulation._boldness, simulation._count);
            Array.Copy(_arrays[6], simulation._loyalty, simulation._count);
            Array.Copy(_arrays[7], simulation._preferred, simulation._count);
            Array.Copy(_arrays[8], simulation._partner, simulation._count);
            Array.Copy(_arrays[9], simulation._state, simulation._count);
            Array.Copy(_arrays[10], simulation._target, simulation._count);
            Array.Copy(_arrays[11], simulation._possessUntil, simulation._count);
            Array.Copy(_arrays[12], simulation._possessedBy, simulation._count);
            Array.Copy(_arrays[13], simulation._chairX, simulation._count);
            Array.Copy(_arrays[14], simulation._chairY, simulation._count);
            Array.Copy(_arrays[15], simulation._chairVx, simulation._count);
            Array.Copy(_arrays[16], simulation._chairVy, simulation._count);
            Array.Copy(_arrays[17], simulation._occupant, simulation._count);
            Array.Copy(_arrays[18], simulation._reservedBy, simulation._count);
            Array.Copy(_arrays[19], simulation._hauntedBy, simulation._count);
            Array.Copy(_arrays[20], simulation._active, simulation._count);
            Array.Copy(_arrays[21], simulation._reserveUntil, simulation._count);
        }
    }
    }
}
