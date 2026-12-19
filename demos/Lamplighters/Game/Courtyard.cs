using System.Numerics;
using Lamplighters.Players;

namespace Lamplighters.Game;

public sealed class PlayerCharacter
{
    internal PlayerCharacter(int slot, Vector2 spawn)
    {
        Slot = slot;
        Spawn = spawn;
        Position = spawn;
    }

    public int Slot { get; }
    public Vector2 Spawn { get; }
    public Vector2 Position { get; internal set; }
    public bool IsFalling { get; internal set; }
    public float RespawnSeconds { get; internal set; }
    public bool Connected { get; internal set; } = true;
}

public sealed class Courtyard
{
    private const float PlayerSpeed = 4.2f;
    private const float InteractionRadius = 1.15f;
    private readonly Vector2[] _lanternPositions =
    [
        new(-7f, -5f), new(-5.4f, -5f), new(-7f, -1.5f), new(-4.3f, 2.5f),
        new(-1f, -4.5f), new(3.5f, -4.5f), new(7f, -4.5f), new(7f, -.8f),
        new(4.5f, 2.8f), new(-1.5f, 5.7f), new(1.5f, 5.7f), new(0f, .2f)
    ];
    private readonly Vector2[] _pressurePlates = [new(-2.4f, 1f), new(2.4f, 1f)];
    private readonly Vector2[] _pits = [new(-6f, 2.4f), new(6f, 2.4f)];
    private readonly PlayerCharacter?[] _characters = new PlayerCharacter[4];
    private readonly bool[] _lanternLit = new bool[12];
    private float _gateGraceSeconds;
    private bool _previousGateOpen;

    public float ElapsedSeconds { get; private set; }
    public float RemainingSeconds => MathF.Max(0f, 120f - ElapsedSeconds);
    public int TeamScore { get; private set; }
    public bool GateOpen { get; private set; }
    public bool ResultsVisible { get; private set; }
    public int LitLanternCount { get; private set; }
    public ReadOnlySpan<Vector2> Lanterns => _lanternPositions;
    public ReadOnlySpan<Vector2> Plates => _pressurePlates;
    public ReadOnlySpan<Vector2> PitPositions => _pits;

    public PlayerCharacter? GetCharacter(int slot) =>
        (uint)(slot - 1) < 4u ? _characters[slot - 1] : null;

    public bool IsLanternLit(int index) => _lanternLit[index];

    public void Step(float deltaTimeSeconds, ReadOnlySpan<PlayerCommand> commands, Players.Players players)
    {
        ArgumentNullException.ThrowIfNull(players);
        if (!float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaTimeSeconds));
        }

        SynchronizePlayers(players);
        if (ResultsVisible)
        {
            foreach (PlayerCommand command in commands)
            {
                if (command.Connected && command.InteractPressed)
                {
                    Restart(players);
                    break;
                }
            }

            return;
        }

        ElapsedSeconds += deltaTimeSeconds;
        if (ElapsedSeconds >= 120f || LitLanternCount == _lanternLit.Length)
        {
            ResultsVisible = true;
            return;
        }

        foreach (PlayerCommand command in commands)
        {
            if ((uint)(command.Slot - 1) >= 4u ||
                _characters[command.Slot - 1] is not { } character ||
                !command.Connected ||
                !character.Connected ||
                character.IsFalling)
            {
                continue;
            }

            Vector2 displacement = command.Move * (PlayerSpeed * deltaTimeSeconds);
            Vector2 next = Vector2.Clamp(
                character.Position + displacement,
                new Vector2(-9f, -6.5f),
                new Vector2(9f, 6.5f));
            if (!GateOpen &&
                ((character.Position.Y <= 4f && next.Y > 4f) || (character.Position.Y > 4f && next.Y <= 4f)) &&
                MathF.Abs(next.X) < 1.2f)
            {
                next.Y = character.Position.Y;
            }

            character.Position = next;
            foreach (Vector2 pit in _pits)
            {
                if (Vector2.DistanceSquared(character.Position, pit) < .42f)
                {
                    character.IsFalling = true;
                    character.RespawnSeconds = 2f;
                    break;
                }
            }
        }

        UpdateGate(deltaTimeSeconds);
        foreach (PlayerCharacter? character in _characters)
        {
            if (character is null || !character.Connected || !character.IsFalling)
            {
                continue;
            }

            character.RespawnSeconds -= deltaTimeSeconds;
            if (character.RespawnSeconds <= 0f)
            {
                character.Position = character.Spawn;
                character.IsFalling = false;
                character.RespawnSeconds = 0f;
            }
        }

        foreach (PlayerCommand command in commands)
        {
            if (!command.Connected || !command.InteractPressed ||
                GetCharacter(command.Slot) is not { Connected: true, IsFalling: false } character)
            {
                continue;
            }

            for (int i = 0; i < _lanternPositions.Length; i++)
            {
                if (_lanternLit[i] ||
                    i is 9 or 10 && !GateOpen ||
                    Vector2.DistanceSquared(character.Position, _lanternPositions[i]) > InteractionRadius * InteractionRadius)
                {
                    continue;
                }

                _lanternLit[i] = true;
                LitLanternCount++;
                TeamScore++;
                players.AwardScore(command.Slot, 1);
                break;
            }
        }

        if (ElapsedSeconds >= 120f || LitLanternCount == _lanternLit.Length)
        {
            ResultsVisible = true;
        }
    }

    private static Vector2 SpawnForSlot(int slot) => new(-7f + (slot - 1) * 1.6f, -5f);

    private void SynchronizePlayers(Players.Players players)
    {
        for (int i = 0; i < _characters.Length; i++)
        {
            PlayerState? player = players.GetPlayer(i + 1);
            if (player is null)
            {
                _characters[i] = null;
                continue;
            }

            PlayerCharacter character = _characters[i] ??= new PlayerCharacter(i + 1, SpawnForSlot(i + 1));
            character.Connected = player.ConnectionState == PlayerConnectionState.Connected;
        }
    }

    private void UpdateGate(float deltaTimeSeconds)
    {
        int firstOccupant = 0;
        int secondOccupant = 0;
        for (int i = 0; i < _characters.Length; i++)
        {
            if (_characters[i] is not { IsFalling: false } character)
            {
                continue;
            }

            if (Vector2.DistanceSquared(character.Position, _pressurePlates[0]) < .64f)
            {
                firstOccupant = character.Slot;
            }

            if (Vector2.DistanceSquared(character.Position, _pressurePlates[1]) < .64f)
            {
                secondOccupant = character.Slot;
            }
        }

        bool occupiedByDifferentPlayers = firstOccupant != 0 && secondOccupant != 0 && firstOccupant != secondOccupant;
        if (occupiedByDifferentPlayers)
        {
            GateOpen = true;
            _gateGraceSeconds = 5f;
        }
        else if (_previousGateOpen)
        {
            _gateGraceSeconds = 5f;
            GateOpen = true;
        }
        else if (GateOpen)
        {
            _gateGraceSeconds -= deltaTimeSeconds;
            if (_gateGraceSeconds <= 0f)
            {
                GateOpen = false;
                _gateGraceSeconds = 0f;
            }
        }

        _previousGateOpen = occupiedByDifferentPlayers;
        if (occupiedByDifferentPlayers)
        {
            _previousGateOpen = true;
        }
        else if (GateOpen)
        {
            _previousGateOpen = false;
        }
    }

    private void Restart(Players.Players players)
    {
        Array.Clear(_lanternLit);
        LitLanternCount = 0;
        ElapsedSeconds = 0f;
        TeamScore = 0;
        GateOpen = false;
        _previousGateOpen = false;
        _gateGraceSeconds = 0f;
        ResultsVisible = false;
        players.ResetScores();
        for (int i = 0; i < _characters.Length; i++)
        {
            if (_characters[i] is { } character)
            {
                character.Position = character.Spawn;
                character.IsFalling = false;
                character.RespawnSeconds = 0f;
            }
        }
    }
}
