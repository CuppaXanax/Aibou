using System.Numerics;
using Aibou.Input;
using Aibou.Platform;

namespace Lamplighters.Players;

public enum PlayerColor : byte
{
    Amber,
    Teal,
    Magenta,
    Lime
}

public enum PlayerConnectionState : byte
{
    Connected,
    Disconnected
}

public sealed class PlayerState
{
    internal PlayerState(int slot, PlayerColor color)
    {
        Slot = slot;
        Color = color;
    }

    public int Slot { get; }
    public PlayerColor Color { get; }
    public int Score { get; internal set; }
    public PlayerConnectionState ConnectionState { get; internal set; }
    public float DisconnectElapsedSeconds { get; internal set; }
}

public readonly record struct PlayerCommand(int Slot, Vector2 Move, bool InteractPressed, bool Connected);

public sealed class Players
{
    public const float DisconnectGraceSeconds = 10f;

    private readonly LocalInputUsers _inputUsers = new(new LocalInputUsersOptions
    {
        MaxUsers = 4,
        JoinPolicy = LocalJoinPolicy.PressToJoin,
        KeyboardCanJoin = true
    });
    private readonly PlayerState?[] _slots = new PlayerState[4];
    private readonly List<PlayerState> _activeList = new(4);
    private readonly PlayerCommand[] _commands = new PlayerCommand[4];
    private readonly GamepadButtons[] _previousButtons = new GamepadButtons[4];
    private readonly float[] _leaveHeldSeconds = new float[4];
    private readonly bool[] _previousInteractKeys = new bool[4];
    private readonly bool[] _previousToggleKeys = new bool[4];
    private readonly IReadOnlyList<PlayerState> _activePlayers;
    private int _commandCount;
    private bool _updating;
    private bool _sharedView;

    public Players()
    {
        _activePlayers = _activeList.AsReadOnly();
        _inputUsers.UserJoined += OnUserJoined;
        _inputUsers.UserLeft += OnUserLeft;
        _inputUsers.DeviceDisconnected += OnDeviceDisconnected;
        _inputUsers.DeviceReconnected += OnDeviceReconnected;
    }

    public IReadOnlyList<PlayerState> ActivePlayers => _activePlayers;
    public bool SharedView => _sharedView;
    public ReadOnlySpan<PlayerCommand> Commands => _commands.AsSpan(0, _commandCount);
    public PlayerState? GetPlayer(int slot) => (uint)(slot - 1) < 4u ? _slots[slot - 1] : null;

    public void Update(IInputState source, float deltaTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaTimeSeconds));
        }

        if (_updating)
        {
            throw new InvalidOperationException("Players cannot be updated reentrantly.");
        }

        _updating = true;
        try
        {
            _inputUsers.Update(source, deltaTimeSeconds);
            _commandCount = 0;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] is not { } player ||
                    _inputUsers.GetUser(i) is not { } inputUser)
                {
                    continue;
                }

                if (player.ConnectionState == PlayerConnectionState.Disconnected)
                {
                    player.DisconnectElapsedSeconds += deltaTimeSeconds;
                    if (player.DisconnectElapsedSeconds >= DisconnectGraceSeconds)
                    {
                        _inputUsers.Leave(i);
                        continue;
                    }
                }

                IInputState input = inputUser.State;
                GamepadState gamepad = input.GetGamepad();
                GamepadButtons pressedButtons = gamepad.Connected
                    ? gamepad.Buttons & ~_previousButtons[i]
                    : GamepadButtons.None;
                _previousButtons[i] = gamepad.Connected ? gamepad.Buttons : GamepadButtons.None;

                Vector2 move = gamepad.Connected
                    ? gamepad.LeftStick
                    : KeyboardMove(input);
                if (move.LengthSquared() > 1f)
                {
                    move = Vector2.Normalize(move);
                }

                bool interactKeyDown = !gamepad.Connected && input.IsKeyDown(KeyCode.E);
                bool interact = gamepad.Connected
                    ? (pressedButtons & GamepadButtons.A) != 0
                    : interactKeyDown && !_previousInteractKeys[i];
                _previousInteractKeys[i] = interactKeyDown;
                bool leaveHeld = gamepad.Connected
                    ? (gamepad.Buttons & GamepadButtons.Back) != 0
                    : input.IsKeyDown(KeyCode.Q);
                bool toggleKeyDown = !gamepad.Connected && input.IsKeyDown(KeyCode.F1);
                bool toggleShared = gamepad.Connected
                    ? (pressedButtons & GamepadButtons.Y) != 0
                    : toggleKeyDown && !_previousToggleKeys[i];
                _previousToggleKeys[i] = toggleKeyDown;

                if (toggleShared)
                {
                    _sharedView = !_sharedView;
                }

                if (leaveHeld)
                {
                    _leaveHeldSeconds[i] += deltaTimeSeconds;
                    if (_leaveHeldSeconds[i] + 1e-5f >= 1f)
                    {
                        _inputUsers.Leave(i);
                        continue;
                    }
                }
                else
                {
                    _leaveHeldSeconds[i] = 0f;
                }

                _commands[_commandCount++] = new PlayerCommand(
                    player.Slot,
                    move,
                    interact,
                    player.ConnectionState == PlayerConnectionState.Connected);
            }
        }
        finally
        {
            _updating = false;
        }
    }

    public bool AwardScore(int slot, int amount)
    {
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount));
        }

        PlayerState? player = GetPlayer(slot);
        if (player is null)
        {
            return false;
        }

        player.Score = checked(player.Score + amount);
        return true;
    }

    public void ResetScores()
    {
        foreach (PlayerState? player in _slots)
        {
            if (player is not null)
            {
                player.Score = 0;
            }
        }
    }

    private void OnUserJoined(LocalInputUser user)
    {
        int index = user.Index;
        var player = new PlayerState(index + 1, (PlayerColor)index);
        _slots[index] = player;
        int insertAt = 0;
        while (insertAt < _activeList.Count && _activeList[insertAt].Slot < player.Slot)
        {
            insertAt++;
        }

        _activeList.Insert(insertAt, player);
    }

    private void OnUserLeft(LocalInputUser user)
    {
        int index = user.Index;
        PlayerState? player = _slots[index];
        _slots[index] = null;
        if (player is not null)
        {
            _activeList.Remove(player);
        }
        _previousButtons[index] = GamepadButtons.None;
        _leaveHeldSeconds[index] = 0f;
        _previousInteractKeys[index] = false;
        _previousToggleKeys[index] = false;
    }

    private void OnDeviceDisconnected(LocalInputUser user)
    {
        if (_slots[user.Index] is { } player)
        {
            player.ConnectionState = PlayerConnectionState.Disconnected;
            player.DisconnectElapsedSeconds = 0f;
        }
    }

    private void OnDeviceReconnected(LocalInputUser user)
    {
        if (_slots[user.Index] is { } player)
        {
            player.ConnectionState = PlayerConnectionState.Connected;
            player.DisconnectElapsedSeconds = 0f;
        }
    }

    private static Vector2 KeyboardMove(IInputState input)
    {
        float x = (input.IsKeyDown(KeyCode.D) || input.IsKeyDown(KeyCode.Right) ? 1f : 0f) -
            (input.IsKeyDown(KeyCode.A) || input.IsKeyDown(KeyCode.Left) ? 1f : 0f);
        float y = (input.IsKeyDown(KeyCode.W) || input.IsKeyDown(KeyCode.Up) ? 1f : 0f) -
            (input.IsKeyDown(KeyCode.S) || input.IsKeyDown(KeyCode.Down) ? 1f : 0f);
        return new Vector2(x, y);
    }
}
