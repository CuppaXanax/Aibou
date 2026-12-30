using System;
using System.Runtime.CompilerServices;

namespace MusicalChairs
{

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
    private int _tick;
    private ulong _rngState;

    internal Simulation(int count, int version, ulong seed)
    {
        _count = count;
        _version = version;
        _rngState = seed;
        EntitySerials = new ulong[count];
        _x = new int[count]; _y = new int[count]; _vx = new int[count]; _vy = new int[count];
        _speed = new int[count]; _boldness = new int[count]; _loyalty = new int[count];
        _preferred = new int[count]; _partner = new int[count]; _state = new int[count];
        _target = new int[count]; _possessUntil = new int[count]; _possessedBy = new int[count];
        _chairX = new int[count]; _chairY = new int[count]; _chairVx = new int[count];
        _chairVy = new int[count]; _occupant = new int[count]; _reservedBy = new int[count];
        _hauntedBy = new int[count]; _active = new int[count]; _reserveUntil = new int[count];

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
        int tick = _tick;
        if (tick % RoundLength == 0)
        {
            ResetRound(tick % ReplayExorcismPeriod == 0);
        }
        if (_version >= 4)
        {
            MoveChairs();
        }
        if (_version >= 2)
        {
            ExpireReservations(tick);
            ResolveReservations(tick);
        }

        for (int i = 0; i < _count; i++)
        {
            int state = _state[i];
            if (state == Possessing && _possessUntil[i] <= tick)
            {
                _state[i] = Searching;
                _target[i] = -1;
                _possessedBy[i] = -1;
                state = Searching;
            }
            if (state == Searching || state == Possessing)
            {
                MoveParticipant(i);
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
                    if (_state[i] == Searching)
                    {
                        _state[i] = Ghost;
                        _target[i] = -1;
                    }
                }
            }
        }
        if (_version >= 6)
        {
            HauntAndPossess(tick);
        }
        _tick = tick + 1;
    }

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

    private void MoveChairs()
    {
        for (int i = 0; i < _count; i++)
        {
            if (_active[i] == 0)
            {
                continue;
            }
            MoveAxis(ref _chairX[i], ref _chairVx[i]);
            MoveAxis(ref _chairY[i], ref _chairVy[i]);
        }
    }

    private void MoveParticipant(int i)
    {
        MoveAxis(ref _x[i], ref _vx[i], _speed[i]);
        MoveAxis(ref _y[i], ref _vy[i], _speed[i]);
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
        if (_version >= 3 && _state[person] == Seated)
        {
            int partner = _partner[person];
            if (person < partner && _state[partner] == Seated &&
                Math.Abs(_target[person] - _target[partner]) != 1 &&
                _loyalty[person] > 192 && (tick & 7) == 0)
            {
                _occupant[_target[person]] = -1;
                _state[person] = Searching;
                _target[person] = -1;
            }
        }
        if (_version >= 2 && _target[person] >= 0)
        {
            return;
        }
        if (_state[person] != Searching && _state[person] != Possessing)
        {
            return;
        }

        int start = (_preferred[person] + (int)(((long)tick * _speed[person] + _boldness[person]) % _count)) % _count;
        int partnerId = _partner[person];
        bool partnerSeated = _version >= 3 && _state[partnerId] == Seated;
        int bestChair = -1;
        long bestScore = long.MinValue;
        for (int option = 0; option < 2; option++)
        {
            int chair = (start + option) % _count;
            if (_version >= 3 && partnerSeated)
            {
                int adjacent = _target[partnerId] + ((person & 1) == 0 ? -1 : 1);
                if (adjacent >= 0 && adjacent < _count && option == 0)
                {
                    chair = adjacent;
                }
            }
            long score = CandidateScore(person, chair, partnerId, partnerSeated);
            if (score > bestScore)
            {
                bestScore = score;
                bestChair = chair;
            }
        }

        for (int option = 0; option < 2; option++)
        {
            int chair = option == 0 ? bestChair : (bestChair + 1) % _count;
            if (chair < 0 || _active[chair] == 0)
            {
                continue;
            }
            int ghost = _hauntedBy[chair];
            if (_version >= 6 && ghost >= 0 && _boldness[person] < _boldness[ghost])
            {
                continue;
            }
            int occupant = _occupant[chair];
            if (occupant >= 0)
            {
                if (_version < 5 || _boldness[person] <= _boldness[occupant])
                {
                    continue;
                }
                _state[occupant] = Searching;
                _target[occupant] = -1;
                _occupant[chair] = -1;
            }
            if (_version >= 2)
            {
                if (_reservedBy[chair] >= 0 && _reservedBy[chair] != person)
                {
                    continue;
                }
                _reservedBy[chair] = person;
                _reserveUntil[chair] = tick + 1;
                _target[person] = chair;
                return;
            }
            _occupant[chair] = person;
            _state[person] = Seated;
            _target[person] = chair;
            return;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long CandidateScore(int person, int chair, int partner, bool partnerSeated)
    {
        long score = chair == _preferred[person] ? 100 : 0;
        if (!partnerSeated)
        {
            return score;
        }
        int chairDistance = Math.Abs(chair - _target[partner]);
        int spatialDistance = Math.Abs(_chairX[chair] - _chairX[_target[partner]]) +
                              Math.Abs(_chairY[chair] - _chairY[_target[partner]]);
        score += chairDistance == 1 ? 2048 : 512 / (1 + chairDistance);
        score += 256 / (1 + spatialDistance);
        score += _loyalty[person] / 32;
        return score;
    }

    private void HauntAndPossess(int tick)
    {
        for (int ghost = 0; ghost < _count; ghost++)
        {
            if (_state[ghost] != Ghost)
            {
                continue;
            }
            int chair = (_preferred[ghost] + tick * 31 + ghost * 17) % _count;
            if (_hauntedBy[chair] < 0)
            {
                _hauntedBy[chair] = ghost;
            }
            if (_version < 7 || (ghost + tick) % 7 != 0)
            {
                continue;
            }
            int victim = (int)(((long)ghost * 48271 + (long)tick * 69621 + _preferred[ghost]) % _count);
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
        for (int i = 0; i < _count; i++)
        {
            AddInt(ref hash, _x[i]); AddInt(ref hash, _y[i]);
            AddInt(ref hash, _vx[i]); AddInt(ref hash, _vy[i]);
            AddInt(ref hash, _speed[i]); AddInt(ref hash, _boldness[i]);
            AddInt(ref hash, _loyalty[i]); AddInt(ref hash, _preferred[i]);
            AddInt(ref hash, _partner[i]); AddInt(ref hash, _state[i]);
            AddInt(ref hash, _target[i]); AddInt(ref hash, _possessUntil[i]);
            AddInt(ref hash, _possessedBy[i]);
        }
        for (int i = 0; i < _count; i++)
        {
            AddInt(ref hash, _chairX[i]); AddInt(ref hash, _chairY[i]);
            AddInt(ref hash, _chairVx[i]); AddInt(ref hash, _chairVy[i]);
            AddInt(ref hash, _occupant[i]); AddInt(ref hash, _reservedBy[i]);
            AddInt(ref hash, _hauntedBy[i]); AddInt(ref hash, _active[i]);
            AddInt(ref hash, _reserveUntil[i]);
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
