using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Input;
using Aibou.Platform;
using Xunit;

namespace Aibou.UnitTests;

public sealed class LocalInputUsersTests
{
    [Fact]
    public void FilteredStates_ExposeOnlyAssignedKeyboardMouseOrRemappedGamepad()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            JoinPolicy = LocalJoinPolicy.Manual,
            ConfigureActions = ConfigureActions
        });
        LocalInputUser keyboard = users.Join(InputDeviceId.KeyboardMouse);
        LocalInputUser gamepad = users.Join(InputDeviceId.Gamepad(2));
        var source = new SimulatedInputState();
        source.PressKey(KeyCode.F);
        source.SetMouseButton(MouseButton.Right, true);
        source.SetMousePosition(new Vector2(30f, 50f));
        source.SetMouseDelta(new Vector2(2f, -1f));
        source.SetGamepad(2, new GamepadState(
            connected: true,
            leftStick: new Vector2(0.1f, 0.1f),
            rightStick: new Vector2(-0.2f, 0.3f),
            leftTrigger: 0f,
            rightTrigger: 0f,
            buttons: GamepadButtons.A));
        users.Update(source, 1f / 60f);

        Assert.True(keyboard.State.IsKeyDown(KeyCode.F));
        Assert.True(keyboard.State.IsMouseButtonDown(MouseButton.Right));
        Assert.Equal(new Vector2(30f, 50f), keyboard.State.MousePosition);
        for (int i = 0; i < 4; i++)
        {
            Assert.False(keyboard.State.GetGamepad(i).Connected);
        }

        Assert.False(gamepad.State.IsKeyDown(KeyCode.F));
        Assert.False(gamepad.State.IsMouseButtonDown(MouseButton.Right));
        Assert.Equal(Vector2.Zero, gamepad.State.MouseDelta);
        Assert.True(gamepad.State.GetGamepad(0).Connected);
        Assert.True(gamepad.State.GetGamepad(0).IsPressed(GamepadButtons.A));
        Assert.Equal(new Vector2(0.1f, 0.1f), gamepad.State.GetGamepad(0).LeftStick);
        Assert.Equal(new Vector2(-0.2f, 0.3f), gamepad.State.GetGamepad(0).RightStick);
        Assert.False(gamepad.State.GetGamepad(1).Connected);
        Assert.True(gamepad.Input.TryGetActionId("Fire", out InputActionId fire));
        Assert.True(gamepad.Input.IsDown(fire));
        Assert.True(keyboard.Input.TryGetActionId("Fire", out InputActionId keyboardFire));
        Assert.False(keyboard.Input.IsDown(keyboardFire));
    }

    [Theory]
    [InlineData(GamepadButtons.Start)]
    [InlineData(GamepadButtons.A)]
    public void PressToJoin_GamepadJoinPressIsConsumed(GamepadButtons button)
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            ConfigureActions = ConfigureActions
        });
        var source = new SimulatedInputState();
        LocalInputUser? joinedEventUser = null;
        users.UserJoined += user => joinedEventUser = user;
        source.SetGamepad(1, Pad(button));

        users.Update(source, 1f / 60f);

        LocalInputUser user = Assert.IsType<LocalInputUser>(users.GetUser(0));
        Assert.Same(user, joinedEventUser);
        Assert.Equal(InputDeviceId.Gamepad(1), user.Device);
        Assert.False(user.State.GetGamepad(0).IsPressed(button));
        Assert.True(user.Input.TryGetActionId(button == GamepadButtons.Start ? "JoinStart" : "Fire", out InputActionId action));
        Assert.False(user.Input.WasPressed(action));
        Assert.False(user.Input.IsDown(action));

        for (int heldFrame = 0; heldFrame < 2; heldFrame++)
        {
            source.NextFrame();
            users.Update(source, 1f / 60f);
            Assert.False(user.Input.IsDown(action));
            Assert.False(user.Input.WasPressed(action));
            Assert.False(user.State.GetGamepad(0).IsPressed(button));
        }

        source.NextFrame();
        source.SetGamepad(1, Pad(GamepadButtons.None));
        users.Update(source, 1f / 60f);
        Assert.False(user.Input.IsDown(action));
        Assert.False(user.Input.WasPressed(action));

        source.NextFrame();
        source.SetGamepad(1, Pad(button));
        users.Update(source, 1f / 60f);
        Assert.True(user.Input.IsDown(action));
        Assert.True(user.Input.WasPressed(action));
    }

    [Fact]
    public void PressToJoin_KeyboardConsumesOnlyTheJoiningKeyAndHonorsJoinGate()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            ConfigureActions = ConfigureActions
        });
        var source = new SimulatedInputState();
        users.IsJoinOpen = false;
        source.PressKey(KeyCode.Enter);
        users.Update(source, 1f / 60f);
        Assert.Empty(users.Users);

        users.IsJoinOpen = true;
        source.NextFrame();
        source.ReleaseKey(KeyCode.Enter);
        source.PressKey(KeyCode.Space);
        source.SetKey(KeyCode.F, true);
        users.Update(source, 1f / 60f);

        LocalInputUser user = Assert.IsType<LocalInputUser>(users.GetUser(0));
        Assert.False(user.State.IsKeyDown(KeyCode.Space));
        Assert.True(user.State.IsKeyDown(KeyCode.F));
        Assert.True(user.Input.TryGetActionId("JoinSpace", out InputActionId joinSpace));
        Assert.False(user.Input.WasPressed(joinSpace));
        Assert.True(user.Input.TryGetActionId("OtherKey", out InputActionId otherKey));
        Assert.True(user.Input.IsDown(otherKey));
    }

    [Fact]
    public void PressToJoin_KeyboardEnterJoinsAndConsumesTheTriggerForItsFirstFrame()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            ConfigureActions = ConfigureActions
        });
        var source = new SimulatedInputState();
        source.PressKey(KeyCode.Enter);

        users.Update(source, 1f / 60f);

        LocalInputUser user = Assert.IsType<LocalInputUser>(users.GetUser(0));
        Assert.Equal(InputDeviceId.KeyboardMouse, user.Device);
        Assert.False(user.State.IsKeyDown(KeyCode.Enter));
    }

    [Theory]
    [InlineData(KeyCode.Enter)]
    [InlineData(KeyCode.Space)]
    public void PressToJoin_KeyboardJoinKeyStaysConsumedUntilRelease(KeyCode key)
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            ConfigureActions = ConfigureActions
        });
        var source = new SimulatedInputState();
        source.PressKey(key);
        users.Update(source, 1f / 60f);

        LocalInputUser user = Assert.IsType<LocalInputUser>(users.GetUser(0));
        string actionName = key == KeyCode.Enter ? "JoinEnter" : "JoinSpace";
        Assert.True(user.Input.TryGetActionId(actionName, out InputActionId action));
        Assert.False(user.Input.WasPressed(action));

        for (int heldFrame = 0; heldFrame < 2; heldFrame++)
        {
            source.NextFrame();
            users.Update(source, 1f / 60f);
            Assert.False(user.State.IsKeyDown(key));
            Assert.False(user.State.WasKeyPressed(key));
            Assert.False(user.Input.IsDown(action));
            Assert.False(user.Input.WasPressed(action));
        }

        source.NextFrame();
        source.ReleaseKey(key);
        users.Update(source, 1f / 60f);
        Assert.False(user.Input.WasPressed(action));
        Assert.True(user.State.WasKeyReleased(key));

        source.NextFrame();
        source.PressKey(key);
        users.Update(source, 1f / 60f);
        Assert.True(user.State.IsKeyDown(key));
        Assert.True(user.Input.IsDown(action));
        Assert.True(user.Input.WasPressed(action));
    }

    [Fact]
    public void PressToJoin_FillsLowestSlotsAndStopsAtCapacity()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            MaxUsers = 2,
            KeyboardCanJoin = false
        });
        var source = new SimulatedInputState();
        source.SetGamepad(0, Pad(GamepadButtons.Start));
        source.SetGamepad(1, Pad(GamepadButtons.A));
        source.SetGamepad(2, Pad(GamepadButtons.Start));
        users.Update(source, 1f / 60f);

        Assert.Equal(2, users.Users.Count);
        Assert.Equal(InputDeviceId.Gamepad(0), users.GetUser(0)!.Device);
        Assert.Equal(InputDeviceId.Gamepad(1), users.GetUser(1)!.Device);
        Assert.Null(users.GetUser(2));
    }

    [Fact]
    public void ManualJoinAndAssignDevice_RejectInvalidCapacityAndTakenDevices()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            MaxUsers = 1,
            JoinPolicy = LocalJoinPolicy.Manual
        });
        LocalInputUser user = users.Join(InputDeviceId.Gamepad(0));

        Assert.Throws<InvalidOperationException>(() => users.Join(InputDeviceId.Gamepad(0)));
        Assert.Throws<InvalidOperationException>(() => users.Join(InputDeviceId.KeyboardMouse));
        Assert.Throws<ArgumentException>(() => users.Join(default));
        Assert.Throws<ArgumentOutOfRangeException>(() => users.AssignDevice(1, InputDeviceId.KeyboardMouse));
        Assert.Throws<ArgumentOutOfRangeException>(() => users.AssignDevice(-1, InputDeviceId.KeyboardMouse));
        Assert.Equal(InputDeviceId.Gamepad(0), user.Device);
        Assert.Throws<ArgumentOutOfRangeException>(() => InputDeviceId.Gamepad(4));

        var assignmentUsers = new LocalInputUsers(new LocalInputUsersOptions
        {
            MaxUsers = 2,
            JoinPolicy = LocalJoinPolicy.Manual
        });
        assignmentUsers.Join(InputDeviceId.KeyboardMouse);
        assignmentUsers.Join(InputDeviceId.Gamepad(0));
        Assert.Throws<InvalidOperationException>(() =>
            assignmentUsers.AssignDevice(0, InputDeviceId.Gamepad(0)));
    }

    [Fact]
    public void DisconnectReconnect_ReleasesActionsAndKeepsSlotAndRaisesTransitionsOnce()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            JoinPolicy = LocalJoinPolicy.Manual,
            ConfigureActions = ConfigureActions
        });
        LocalInputUser user = users.Join(InputDeviceId.Gamepad(2));
        int disconnected = 0;
        int reconnected = 0;
        users.DeviceDisconnected += disconnectedUser =>
        {
            Assert.Same(user, disconnectedUser);
            disconnected++;
        };
        users.DeviceReconnected += reconnectedUser =>
        {
            Assert.Same(user, reconnectedUser);
            reconnected++;
        };
        var source = new SimulatedInputState();
        source.SetGamepad(2, Pad(GamepadButtons.A));
        users.Update(source, 1f / 60f);
        Assert.True(user.Input.TryGetActionId("Fire", out InputActionId fire));
        Assert.True(user.Input.IsDown(fire));

        source.NextFrame();
        source.SetGamepad(2, default);
        users.Update(source, 1f / 60f);
        Assert.False(user.IsConnected);
        Assert.Equal(InputDeviceId.Gamepad(2), user.Device);
        Assert.False(user.State.GetGamepad(0).Connected);
        Assert.False(user.Input.IsDown(fire));
        Assert.True(user.Input.WasReleased(fire));
        Assert.Equal(1, disconnected);

        source.NextFrame();
        users.Update(source, 1f / 60f);
        Assert.Equal(1, disconnected);

        source.NextFrame();
        source.SetGamepad(2, Pad(GamepadButtons.A));
        users.Update(source, 1f / 60f);
        Assert.True(user.IsConnected);
        Assert.Same(user, users.GetUser(user.Index));
        Assert.Equal(1, reconnected);

        source.NextFrame();
        users.Update(source, 1f / 60f);
        Assert.Equal(1, reconnected);
    }

    [Fact]
    public void Update_RaisesDisconnectReconnectThenJoinAfterAllUserStatesAreFinal()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            ConfigureActions = ConfigureActions
        });
        LocalInputUser disconnectedUser = users.Join(InputDeviceId.Gamepad(0));
        LocalInputUser reconnectingUser = users.Join(InputDeviceId.Gamepad(1));
        var source = new SimulatedInputState();
        source.SetGamepad(0, Pad(GamepadButtons.None));
        users.Update(source, 1f / 60f);

        var order = new List<string>();
        users.DeviceDisconnected += user => order.Add($"disconnect:{user.Index}");
        users.DeviceReconnected += user => order.Add($"reconnect:{user.Index}");
        users.UserJoined += user => order.Add($"join:{user.Index}:{user.State.GetGamepad(0).Connected}");
        source.NextFrame();
        source.SetGamepad(0, default);
        source.SetGamepad(1, Pad(GamepadButtons.None));
        source.SetGamepad(2, Pad(GamepadButtons.Start));
        users.Update(source, 1f / 60f);

        Assert.Same(disconnectedUser, users.GetUser(0));
        Assert.Same(reconnectingUser, users.GetUser(1));
        Assert.Equal(new[] { "disconnect:0", "reconnect:1", "join:2:True" }, order);
    }

    [Fact]
    public void Leave_FreesSlotWithoutCompactingAndUsersRemainSlotOrdered()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            MaxUsers = 3,
            JoinPolicy = LocalJoinPolicy.Manual
        });
        LocalInputUser first = users.Join(InputDeviceId.Gamepad(0));
        LocalInputUser second = users.Join(InputDeviceId.Gamepad(1));
        LocalInputUser third = users.Join(InputDeviceId.Gamepad(2));

        Assert.True(users.Leave(second.Index));
        Assert.False(users.Leave(second.Index));
        LocalInputUser replacement = users.Join(InputDeviceId.KeyboardMouse);

        Assert.Same(first, users.GetUser(0));
        Assert.Same(replacement, users.GetUser(1));
        Assert.Same(third, users.GetUser(2));
        Assert.Equal(new[] { first, replacement, third }, users.Users);
        Assert.Null(second.Device);
    }

    [Fact]
    public void EachUserGetsAnIndependentManagerAndRebinding()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            JoinPolicy = LocalJoinPolicy.Manual,
            ConfigureActions = static manager =>
            {
                InputActionMap map = manager.CreateActionMap("Gameplay");
                map.AddButton("Jump", InputBinding.FromKey(KeyCode.Space));
            }
        });
        LocalInputUser first = users.Join(InputDeviceId.KeyboardMouse);
        LocalInputUser second = users.Join(InputDeviceId.Gamepad(0));
        Assert.True(first.Input.TryGetActionId("Jump", out InputActionId firstJump));
        Assert.True(second.Input.TryGetActionId("Jump", out InputActionId secondJump));

        first.Input.Rebind(firstJump, 0, InputBinding.FromKey(KeyCode.Enter));

        Assert.Equal(InputBinding.FromKey(KeyCode.Enter), first.Input.GetBindings(firstJump)[0]);
        Assert.Equal(InputBinding.FromKey(KeyCode.Space), second.Input.GetBindings(secondJump)[0]);
        Assert.NotSame(first.Input, second.Input);
    }

    [Fact]
    public void SimulatedInputUsers_AreDeterministicAcrossRuns()
    {
        Assert.Equal(Replay(), Replay());
    }

    [Fact]
    public void SteadyStateUpdate_DoesNotAllocatePerFrame()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            JoinPolicy = LocalJoinPolicy.Manual,
            ConfigureActions = ConfigureActions
        });
        users.Join(InputDeviceId.KeyboardMouse);
        users.Join(InputDeviceId.Gamepad(0));
        var source = new SimulatedInputState();
        source.SetGamepad(0, Pad(GamepadButtons.A));
        users.Update(source, 1f / 60f);
        source.NextFrame();
        users.Update(source, 1f / 60f);

        long before = GC.GetAllocatedBytesForCurrentThread();
        users.Update(source, 1f / 60f);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void AddLocalInputUsers_RegistersTheConfiguredSingleton()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .AddLocalInputUsers(options => options.JoinPolicy = LocalJoinPolicy.Manual)
            .Build();

        LocalInputUsers users = host.Services.GetRequiredService<LocalInputUsers>();
        Assert.Empty(users.Users);
        Assert.Same(users, host.Services.GetRequiredService<LocalInputUsers>());
        Assert.Equal("KeyboardMouse", InputDeviceId.KeyboardMouse.ToString());
        Assert.Equal("Gamepad3", InputDeviceId.Gamepad(3).ToString());
    }

    private static string[] Replay()
    {
        var users = new LocalInputUsers(new LocalInputUsersOptions
        {
            ConfigureActions = ConfigureActions
        });
        var source = new SimulatedInputState();
        var frames = new List<string>();
        for (int frame = 0; frame < 5; frame++)
        {
            if (frame == 0)
            {
                source.SetGamepad(1, Pad(GamepadButtons.Start));
            }
            else if (frame == 1)
            {
                source.NextFrame();
            }
            else if (frame == 2)
            {
                source.NextFrame();
                source.SetGamepad(1, default);
            }
            else if (frame == 3)
            {
                source.NextFrame();
                source.SetGamepad(1, Pad(GamepadButtons.A));
            }
            else
            {
                source.NextFrame();
                source.PressKey(KeyCode.Enter);
            }

            users.Update(source, 1f / 60f);
            LocalInputUser? user = users.GetUser(0);
            frames.Add(user is null
                ? "empty"
                : $"{user.Index}:{user.Device}:{user.IsConnected}:{user.Input.IsDown(new InputActionId(0))}:{user.Input.WasPressed(new InputActionId(0))}");
        }

        return [.. frames];
    }

    private static void ConfigureActions(InputManager manager)
    {
        InputActionMap map = manager.CreateActionMap("Gameplay");
        map.AddButton("Fire", InputBinding.FromGamepadButton(GamepadButtons.A));
        map.AddButton("JoinStart", InputBinding.FromGamepadButton(GamepadButtons.Start));
        map.AddButton("JoinEnter", InputBinding.FromKey(KeyCode.Enter));
        map.AddButton("JoinSpace", InputBinding.FromKey(KeyCode.Space));
        map.AddButton("OtherKey", InputBinding.FromKey(KeyCode.F));
        manager.PushContext("Gameplay");
    }

    private static GamepadState Pad(GamepadButtons buttons) =>
        new(
            connected: true,
            leftStick: Vector2.Zero,
            rightStick: Vector2.Zero,
            leftTrigger: 0f,
            rightTrigger: 0f,
            buttons);
}
