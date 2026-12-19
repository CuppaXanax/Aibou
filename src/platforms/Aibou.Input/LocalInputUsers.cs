using Aibou.Platform;

namespace Aibou.Input;

/// <summary>Manages up to four local users, their device assignments, and independent action managers.</summary>
public sealed class LocalInputUsers
{
    private const int GamepadCount = 4;
    private const GamepadButtons JoinButtons = GamepadButtons.Start | GamepadButtons.A;

    private readonly int _maxUsers;
    private readonly LocalJoinPolicy _joinPolicy;
    private readonly Action<InputManager>? _configureActions;
    private readonly bool _keyboardCanJoin;
    private readonly LocalInputUser?[] _slots;
    private readonly List<LocalInputUser> _users;
    private readonly IReadOnlyList<LocalInputUser> _usersView;
    private readonly GamepadState[] _gamepads = new GamepadState[GamepadCount];
    private readonly GamepadButtons[] _previousGamepadButtons = new GamepadButtons[GamepadCount];
    private readonly LocalInputUser?[] _disconnectedEvents;
    private readonly LocalInputUser?[] _reconnectedEvents;
    private readonly LocalInputUser?[] _joinedEvents;
    private readonly LocalInputUser?[] _pendingJoinedEvents;
    private readonly LocalInputUser?[] _automaticJoinedUsers;
    private int _disconnectedEventCount;
    private int _reconnectedEventCount;
    private int _joinedEventCount;
    private int _pendingJoinedEventCount;
    private int _automaticJoinedUserCount;
    private bool _updating;

    /// <summary>Creates a manager using the supplied validated options.</summary>
    /// <param name="options">Capacity, joining, and per-user action configuration.</param>
    /// <exception cref="ArgumentOutOfRangeException">An option is outside its supported range.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> contains an unsupported join policy.</exception>
    public LocalInputUsers(LocalInputUsersOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaxUsers is < 1 or > GamepadCount)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxUsers must be between 1 and 4.");
        }

        if (options.JoinPolicy is not LocalJoinPolicy.Manual and not LocalJoinPolicy.PressToJoin)
        {
            throw new ArgumentException("JoinPolicy must be Manual or PressToJoin.", nameof(options));
        }

        _maxUsers = options.MaxUsers;
        _joinPolicy = options.JoinPolicy;
        _configureActions = options.ConfigureActions;
        _keyboardCanJoin = options.KeyboardCanJoin;
        _slots = new LocalInputUser[_maxUsers];
        _users = new List<LocalInputUser>(_maxUsers);
        _usersView = _users.AsReadOnly();
        _disconnectedEvents = new LocalInputUser[_maxUsers];
        _reconnectedEvents = new LocalInputUser[_maxUsers];
        _joinedEvents = new LocalInputUser[_maxUsers];
        _pendingJoinedEvents = new LocalInputUser[_maxUsers];
        _automaticJoinedUsers = new LocalInputUser[_maxUsers];
    }

    /// <summary>Gets the joined users in stable slot order.</summary>
    public IReadOnlyList<LocalInputUser> Users => _usersView;

    /// <summary>Gets or sets whether automatic joining is open.</summary>
    public bool IsJoinOpen { get; set; } = true;

    /// <summary>Raised after a user's state for the current update has been evaluated.</summary>
    public event Action<LocalInputUser>? UserJoined;

    /// <summary>Raised after a user leaves its slot.</summary>
    public event Action<LocalInputUser>? UserLeft;

    /// <summary>Raised once after an assigned gamepad becomes disconnected.</summary>
    public event Action<LocalInputUser>? DeviceDisconnected;

    /// <summary>Raised once after an assigned gamepad reconnects at the same platform slot.</summary>
    public event Action<LocalInputUser>? DeviceReconnected;

    /// <summary>Gets the joined user at <paramref name="index"/>, or <see langword="null"/> when the slot is empty or out of range.</summary>
    public LocalInputUser? GetUser(int index) =>
        (uint)index < (uint)_slots.Length ? _slots[index] : null;

    /// <summary>Adds a user to the lowest free slot and assigns its device.</summary>
    /// <param name="device">The device to assign to the new user.</param>
    /// <returns>The newly created user.</returns>
    /// <exception cref="ArgumentException"><paramref name="device"/> is not a supported device identifier.</exception>
    /// <exception cref="InvalidOperationException">All slots are occupied or the device is already assigned.</exception>
    public LocalInputUser Join(InputDeviceId device)
    {
        ValidateDevice(device);
        if (IsDeviceTaken(device))
        {
            throw new InvalidOperationException($"Device '{device}' is already assigned to a local user.");
        }

        int slot = FindFreeSlot();
        if (slot < 0)
        {
            throw new InvalidOperationException("All local input-user slots are occupied.");
        }

        LocalInputUser user = CreateUser(slot, device);
        AddUser(user);
        _pendingJoinedEvents[_pendingJoinedEventCount++] = user;
        return user;
    }

    /// <summary>Leaves the user in <paramref name="index"/> without moving other users.</summary>
    /// <returns><see langword="true"/> if a joined user left; otherwise, <see langword="false"/>.</returns>
    public bool Leave(int index)
    {
        if ((uint)index >= (uint)_slots.Length || _slots[index] is not { } user)
        {
            return false;
        }

        _slots[index] = null;
        user.Device = null;
        user.IsConnected = false;
        RemoveUser(user);
        RemovePendingJoinedEvent(user);
        UserLeft?.Invoke(user);
        return true;
    }

    /// <summary>Assigns another unclaimed device to a joined user.</summary>
    /// <param name="index">The stable slot index of a joined user.</param>
    /// <param name="device">The device to assign.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> does not contain a joined user.</exception>
    /// <exception cref="ArgumentException"><paramref name="device"/> is not a supported device identifier.</exception>
    /// <exception cref="InvalidOperationException">Another user already has <paramref name="device"/> assigned.</exception>
    public void AssignDevice(int index, InputDeviceId device)
    {
        if ((uint)index >= (uint)_slots.Length || _slots[index] is not { } user)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "The index must identify a joined user.");
        }

        ValidateDevice(device);
        if (user.Device == device)
        {
            return;
        }

        if (IsDeviceTaken(device, exceptIndex: index))
        {
            throw new InvalidOperationException($"Device '{device}' is already assigned to another local user.");
        }

        user.Device = device;
        user.IsConnected = true;
    }

    /// <summary>Polls devices, performs automatic joins and hot-plug transitions, then updates each user's manager.</summary>
    /// <param name="source">The platform input snapshot.</param>
    /// <param name="deltaTimeSeconds">The frame duration in seconds passed to each user's manager.</param>
    public void Update(IInputState source, float deltaTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (_updating)
        {
            throw new InvalidOperationException("Local input users cannot be updated reentrantly.");
        }

        _updating = true;
        try
        {
            _disconnectedEventCount = 0;
            _reconnectedEventCount = 0;
            _joinedEventCount = 0;
            _automaticJoinedUserCount = 0;
            for (int i = 0; i < _pendingJoinedEventCount; i++)
            {
                _joinedEvents[_joinedEventCount++] = _pendingJoinedEvents[i];
                _pendingJoinedEvents[i] = null;
            }

            _pendingJoinedEventCount = 0;
            for (int i = 0; i < GamepadCount; i++)
            {
                _gamepads[i] = source.GetGamepad(i);
            }

            UpdateConnections();
            JoinFromInput(source);
            UpdateManagers(source, deltaTimeSeconds);
            RaiseQueuedEvents();
        }
        finally
        {
            for (int i = 0; i < GamepadCount; i++)
            {
                _previousGamepadButtons[i] = _gamepads[i].Connected
                    ? _gamepads[i].Buttons
                    : GamepadButtons.None;
            }

            Array.Clear(_disconnectedEvents);
            Array.Clear(_reconnectedEvents);
            Array.Clear(_joinedEvents);
            Array.Clear(_automaticJoinedUsers);
            _disconnectedEventCount = 0;
            _reconnectedEventCount = 0;
            _joinedEventCount = 0;
            _automaticJoinedUserCount = 0;
            _updating = false;
        }
    }

    private void UpdateConnections()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is not { Device: { Kind: InputDeviceKind.Gamepad } device } user)
            {
                continue;
            }

            bool connected = _gamepads[device.Index].Connected;
            if (connected == user.IsConnected)
            {
                continue;
            }

            user.IsConnected = connected;
            if (connected)
            {
                _reconnectedEvents[_reconnectedEventCount++] = user;
            }
            else
            {
                _disconnectedEvents[_disconnectedEventCount++] = user;
            }
        }
    }

    private void JoinFromInput(IInputState source)
    {
        if (_joinPolicy != LocalJoinPolicy.PressToJoin || !IsJoinOpen)
        {
            return;
        }

        if (_keyboardCanJoin &&
            !IsDeviceTaken(InputDeviceId.KeyboardMouse))
        {
            bool enterPressed = source.WasKeyPressed(KeyCode.Enter);
            bool spacePressed = source.WasKeyPressed(KeyCode.Space);
            if (enterPressed || spacePressed)
            {
                AddAutomaticUser(InputDeviceId.KeyboardMouse);
            }
        }

        for (int i = 0; i < GamepadCount; i++)
        {
            if (!_gamepads[i].Connected)
            {
                continue;
            }

            InputDeviceId device = InputDeviceId.Gamepad(i);
            if (IsDeviceTaken(device))
            {
                continue;
            }

            GamepadButtons pressedJoinButtons =
                (_gamepads[i].Buttons & JoinButtons) &
                ~(_previousGamepadButtons[i] & JoinButtons);
            if (pressedJoinButtons != GamepadButtons.None)
            {
                AddAutomaticUser(device);
            }
        }
    }

    private void AddAutomaticUser(InputDeviceId device)
    {
        int slot = FindFreeSlot();
        if (slot < 0)
        {
            return;
        }

        LocalInputUser user = CreateUser(slot, device);
        AddUser(user);
        _joinedEvents[_joinedEventCount++] = user;
        _automaticJoinedUsers[_automaticJoinedUserCount++] = user;
    }

    private void UpdateManagers(IInputState source, float deltaTimeSeconds)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is not { } user)
            {
                continue;
            }

            user.FilteredState.SetFrame(
                source,
                _gamepads,
                user.Device,
                user.IsConnected,
                consumeEnter: false,
                consumeSpace: false,
                consumeGamepadButtons: GamepadButtons.None);

            for (int joinedIndex = 0; joinedIndex < _automaticJoinedUserCount; joinedIndex++)
            {
                if (ReferenceEquals(_automaticJoinedUsers[joinedIndex], user))
                {
                    SetJoinConsumption(user, source);
                    break;
                }
            }

            ((InputManager)user.Input).Update(user.State, deltaTimeSeconds);
        }
    }

    private void SetJoinConsumption(LocalInputUser user, IInputState source)
    {
        InputDeviceId device = user.Device!.Value;
        bool consumeEnter = device.Kind == InputDeviceKind.KeyboardMouse &&
            source.WasKeyPressed(KeyCode.Enter);
        bool consumeSpace = device.Kind == InputDeviceKind.KeyboardMouse &&
            source.WasKeyPressed(KeyCode.Space);
        GamepadButtons consumeButtons = device.Kind == InputDeviceKind.Gamepad
            ? _gamepads[device.Index].Buttons & JoinButtons & ~_previousGamepadButtons[device.Index]
            : GamepadButtons.None;
        user.FilteredState.SetFrame(
            source,
            _gamepads,
            user.Device,
            user.IsConnected,
            consumeEnter,
            consumeSpace,
            consumeButtons);
    }

    private void RaiseQueuedEvents()
    {
        for (int i = 0; i < _disconnectedEventCount; i++)
        {
            LocalInputUser user = _disconnectedEvents[i] ??
                throw new InvalidOperationException("A queued disconnect event has no user.");
            DeviceDisconnected?.Invoke(user);
        }

        for (int i = 0; i < _reconnectedEventCount; i++)
        {
            LocalInputUser user = _reconnectedEvents[i] ??
                throw new InvalidOperationException("A queued reconnect event has no user.");
            DeviceReconnected?.Invoke(user);
        }

        for (int i = 0; i < _joinedEventCount; i++)
        {
            LocalInputUser user = _joinedEvents[i] ??
                throw new InvalidOperationException("A queued join event has no user.");
            UserJoined?.Invoke(user);
        }
    }

    private LocalInputUser CreateUser(int slot, InputDeviceId device)
    {
        var manager = new InputManager();
        _configureActions?.Invoke(manager);
        var state = new LocalInputUserState();
        return new LocalInputUser(slot, device, state, manager);
    }

    private void AddUser(LocalInputUser user)
    {
        _slots[user.Index] = user;
        int insertAt = 0;
        while (insertAt < _users.Count && _users[insertAt].Index < user.Index)
        {
            insertAt++;
        }

        _users.Insert(insertAt, user);
    }

    private void RemoveUser(LocalInputUser user)
    {
        _users.Remove(user);
    }

    private void RemovePendingJoinedEvent(LocalInputUser user)
    {
        for (int i = 0; i < _pendingJoinedEventCount; i++)
        {
            if (!ReferenceEquals(_pendingJoinedEvents[i], user))
            {
                continue;
            }

            for (int move = i; move < _pendingJoinedEventCount - 1; move++)
            {
                _pendingJoinedEvents[move] = _pendingJoinedEvents[move + 1];
            }

            _pendingJoinedEvents[--_pendingJoinedEventCount] = null;
            return;
        }
    }

    private int FindFreeSlot()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is null)
            {
                return i;
            }
        }

        return -1;
    }

    private bool IsDeviceTaken(InputDeviceId device, int exceptIndex = -1)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (i != exceptIndex && _slots[i]?.Device == device)
            {
                return true;
            }
        }

        return false;
    }

    private static void ValidateDevice(InputDeviceId device)
    {
        if (!device.IsValid)
        {
            throw new ArgumentException("Device must be InputDeviceId.KeyboardMouse or InputDeviceId.Gamepad(index).", nameof(device));
        }
    }
}
