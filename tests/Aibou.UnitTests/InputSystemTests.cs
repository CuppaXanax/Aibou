using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Input;
using Aibou.Platform;
using Xunit;

namespace Aibou.UnitTests;

public sealed class InputSystemTests
{
    [Fact]
    public void Composite2D_DiagonalNormalization_AndGamepadLeftStickRadialDeadzone()
    {
        var input = new InputManager();
        InputActionMap gameplay = input.CreateActionMap("Gameplay");
        InputActionId move = gameplay.AddAxis2D(
            "Move",
            InputBinding.FromComposite2D(KeyCode.W, KeyCode.S, KeyCode.A, KeyCode.D, normalize: true),
            InputBinding.FromGamepadLeftStick(deadzone: 0.2f, controllerIndex: 0));
        input.PushContext("Gameplay");

        var sim = new SimulatedInputState();

        // Diagonal W + D must be normalized to unit length.
        sim.PressKey(KeyCode.W);
        sim.PressKey(KeyCode.D);
        input.Update(sim, 0.016f);

        Vector2 diagonal = input.GetAxis2D(move);
        Assert.InRange(diagonal.Length(), 0.999f, 1.001f);
        Assert.InRange(diagonal.X, 0.706f, 0.708f);
        Assert.InRange(diagonal.Y, 0.706f, 0.708f);
        Assert.True(input.IsDown(move));

        // Release keys and place gamepad stick inside radial deadzone (length ~0.141 < 0.2) -> zero.
        sim.NextFrame();
        sim.ReleaseKey(KeyCode.W);
        sim.ReleaseKey(KeyCode.D);
        sim.SetGamepad(0, new GamepadState(
            connected: true,
            leftStick: new Vector2(0.1f, 0.1f),
            rightStick: Vector2.Zero,
            leftTrigger: 0f,
            rightTrigger: 0f,
            buttons: GamepadButtons.None));
        input.Update(sim, 0.016f);

        Assert.Equal(Vector2.Zero, input.GetAxis2D(move));
        Assert.False(input.IsDown(move));

        // Push stick outside radial deadzone (0.6, 0) -> rescaled to (0.6 - 0.2) / (1 - 0.2) = 0.5.
        sim.NextFrame();
        sim.SetGamepad(0, new GamepadState(
            connected: true,
            leftStick: new Vector2(0.6f, 0f),
            rightStick: Vector2.Zero,
            leftTrigger: 0f,
            rightTrigger: 0f,
            buttons: GamepadButtons.None));
        input.Update(sim, 0.016f);

        Vector2 stick = input.GetAxis2D(move);
        Assert.InRange(stick.X, 0.499f, 0.501f);
        Assert.InRange(stick.Y, -0.001f, 0.001f);
        Assert.True(input.IsDown(move));
    }

    [Fact]
    public void ContextStackShadowing_PauseMenuBlocksGameplay_AndRestoresOnPop()
    {
        var input = new InputManager();
        InputActionMap gameplay = input.CreateActionMap("Gameplay", consumeLowerContexts: false);
        InputActionId jump = gameplay.AddButton("Jump", InputBinding.FromKey(KeyCode.Space));

        InputActionMap pause = input.CreateActionMap("PauseMenu", consumeLowerContexts: true);
        InputActionId resume = pause.AddButton("Resume", InputBinding.FromKey(KeyCode.Escape));

        input.PushContext("Gameplay");
        Assert.Equal("Gameplay", input.ActiveContextName);

        var sim = new SimulatedInputState();
        sim.PressKey(KeyCode.Space);
        input.Update(sim, 0.016f);
        Assert.True(input.IsDown(jump));
        Assert.True(input.WasPressed(jump));

        // Push PauseMenu with ConsumeLowerContexts = true while Space is still held.
        input.PushContext("PauseMenu");
        Assert.Equal("PauseMenu", input.ActiveContextName);

        sim.NextFrame();
        sim.PressKey(KeyCode.Escape);
        input.Update(sim, 0.016f);

        // Gameplay action is shadowed and transitions cleanly to released; PauseMenu action fires.
        Assert.False(input.IsDown(jump));
        Assert.True(input.WasReleased(jump));
        Assert.True(input.IsDown(resume));
        Assert.True(input.WasPressed(resume));

        // Pop PauseMenu -> Gameplay is restored cleanly.
        Assert.True(input.PopContext());
        Assert.Equal("Gameplay", input.ActiveContextName);

        sim.NextFrame();
        sim.ReleaseKey(KeyCode.Escape);
        input.Update(sim, 0.016f);

        Assert.True(input.IsDown(jump));
        Assert.True(input.WasPressed(jump));
        Assert.False(input.IsDown(resume));
        Assert.True(input.WasReleased(resume));
    }

    [Fact]
    public void RuntimeRebinding_ResetToDefaults_AndAotJsonProfileRoundTrip()
    {
        var input = new InputManager();
        InputActionMap gameplay = input.CreateActionMap("Gameplay");
        InputActionId jump = gameplay.AddButton("Jump", InputBinding.FromKey(KeyCode.Space));
        InputActionId throttle = gameplay.AddAxis1D(
            "Throttle",
            InputBinding.FromComposite1D(KeyCode.S, KeyCode.W),
            InputBinding.FromGamepadTrigger(left: false, threshold: 0.1f));
        InputActionId move = gameplay.AddAxis2D(
            "Move",
            InputBinding.FromComposite2D(KeyCode.W, KeyCode.S, KeyCode.A, KeyCode.D));
        input.PushContext("Gameplay");

        var sim = new SimulatedInputState();

        // Rebind Jump from Space to E and add a secondary gamepad binding.
        input.Rebind(jump, 0, InputBinding.FromKey(KeyCode.E));
        input.AddBinding(jump, InputBinding.FromGamepadButton(GamepadButtons.A));

        sim.PressKey(KeyCode.Space);
        input.Update(sim, 0.016f);
        Assert.False(input.IsDown(jump));

        sim.NextFrame();
        sim.ReleaseKey(KeyCode.Space);
        sim.PressKey(KeyCode.E);
        input.Update(sim, 0.016f);
        Assert.True(input.IsDown(jump));

        // Export to reflection-free AOT JSON profile.
        string json = InputProfileSerializer.ExportProfileJson(input);
        Assert.Contains("\"Jump\"", json, StringComparison.Ordinal);
        Assert.Contains("\"E\"", json, StringComparison.Ordinal);
        Assert.Contains("\"GamepadButton\"", json, StringComparison.Ordinal);

        // Reset to defaults -> Space works again, E does not.
        input.ResetBindingsToDefault();
        sim.NextFrame();
        input.Update(sim, 0.016f);
        Assert.False(input.IsDown(jump));

        sim.NextFrame();
        sim.ReleaseKey(KeyCode.E);
        sim.PressKey(KeyCode.Space);
        input.Update(sim, 0.016f);
        Assert.True(input.IsDown(jump));

        // Import saved JSON profile -> custom E + Gamepad A bindings are restored.
        InputProfileSerializer.ImportProfileJson(input, json);
        sim.NextFrame();
        sim.ReleaseKey(KeyCode.Space);
        sim.PressKey(KeyCode.E);
        input.Update(sim, 0.016f);
        Assert.True(input.IsDown(jump));
        Assert.Equal(2, input.GetBindings(jump).Count);
        Assert.Equal(2, input.GetBindings(throttle).Count);
        Assert.Single(input.GetBindings(move));
    }

    [Fact]
    public void SimulatedInputState_FrameEdgeTransitions_HoldDuration_AndActiveDeviceAutoSwitching()
    {
        var input = new InputManager();
        InputActionMap gameplay = input.CreateActionMap("Gameplay");
        InputActionId fire = gameplay.AddButton(
            "Fire",
            InputBinding.FromKey(KeyCode.F),
            InputBinding.FromGamepadButton(GamepadButtons.A));
        input.PushContext("Gameplay");

        Assert.Equal(InputDeviceKind.None, input.ActiveDeviceKind);

        var sim = new SimulatedInputState();

        // Frame 1: Press F -> WasPressed=true, IsDown=true, HoldDuration=0.1s, Device=KeyboardMouse.
        sim.PressKey(KeyCode.F);
        Assert.True(sim.IsKeyDown(KeyCode.F));
        Assert.True(sim.WasKeyPressed(KeyCode.F));
        Assert.False(sim.WasKeyReleased(KeyCode.F));

        input.Update(sim, 0.1f);
        InputActionState f1 = input.GetState(fire);
        Assert.True(f1.WasPressed);
        Assert.True(f1.IsDown);
        Assert.False(f1.WasReleased);
        Assert.InRange(f1.HoldDurationSeconds, 0.099f, 0.101f);
        Assert.Equal(InputDeviceKind.KeyboardMouse, input.ActiveDeviceKind);

        // Frame 2: Held -> WasPressed=false, IsDown=true, HoldDuration=0.25s.
        sim.NextFrame();
        Assert.True(sim.IsKeyDown(KeyCode.F));
        Assert.False(sim.WasKeyPressed(KeyCode.F));

        input.Update(sim, 0.15f);
        InputActionState f2 = input.GetState(fire);
        Assert.False(f2.WasPressed);
        Assert.True(f2.IsDown);
        Assert.False(f2.WasReleased);
        Assert.InRange(f2.HoldDurationSeconds, 0.249f, 0.251f);

        // Frame 3: Release F -> WasReleased=true, IsDown=false, HoldDuration=0.
        sim.NextFrame();
        sim.ReleaseKey(KeyCode.F);
        Assert.False(sim.IsKeyDown(KeyCode.F));
        Assert.True(sim.WasKeyReleased(KeyCode.F));

        input.Update(sim, 0.1f);
        InputActionState f3 = input.GetState(fire);
        Assert.False(f3.WasPressed);
        Assert.False(f3.IsDown);
        Assert.True(f3.WasReleased);
        Assert.Equal(0f, f3.HoldDurationSeconds);

        // Frame 4: Gamepad button switches ActiveDeviceKind to Gamepad.
        sim.NextFrame();
        sim.SetGamepad(0, new GamepadState(
            connected: true,
            leftStick: Vector2.Zero,
            rightStick: Vector2.Zero,
            leftTrigger: 0f,
            rightTrigger: 0f,
            buttons: GamepadButtons.A));
        input.Update(sim, 0.016f);
        Assert.True(input.WasPressed(fire));
        Assert.Equal(InputDeviceKind.Gamepad, input.ActiveDeviceKind);

        // Frame 5: Direct virtual injection switches ActiveDeviceKind to Simulated and clears after 1 frame.
        sim.NextFrame();
        sim.SetGamepad(0, default);
        input.InjectButton(fire, true);
        input.Update(sim, 0.016f);
        Assert.True(input.IsDown(fire));
        Assert.Equal(InputDeviceKind.Simulated, input.ActiveDeviceKind);

        sim.NextFrame();
        input.Update(sim, 0.016f);
        Assert.False(input.IsDown(fire));
        Assert.True(input.WasReleased(fire));
    }

    [Fact]
    public void InputRecording_ReplaysKeyboardMouseAndGamepadFramesThroughInputPipeline()
    {
        var source = new SimulatedInputState();
        var recording = new InputRecording();
        source.SetMousePosition(new Vector2(12f, 34f));
        source.SetMouseDelta(new Vector2(2f, -3f));
        source.SetScrollDelta(1.5f);
        source.PressKey(KeyCode.F);
        source.SetMouseButton(MouseButton.Right, true);
        source.SetGamepad(1, new GamepadState(
            connected: true,
            leftStick: new Vector2(0.25f, -0.5f),
            rightStick: Vector2.Zero,
            leftTrigger: 0.3f,
            rightTrigger: 0f,
            buttons: GamepadButtons.A));
        recording.CaptureFrame(source);

        source.NextFrame();
        source.ReleaseKey(KeyCode.F);
        source.SetMouseButton(MouseButton.Right, false);
        source.SetMouseDelta(Vector2.Zero);
        source.SetScrollDelta(0f);
        source.SetGamepad(1, default);
        recording.CaptureFrame(source);

        Assert.Equal(2, recording.FrameCount);
        InputRecordingPlayer player = recording.CreatePlayer();
        Assert.Equal(-1, player.CurrentFrameIndex);

        var input = new InputManager();
        InputActionMap map = input.CreateActionMap("Gameplay");
        InputActionId fire = map.AddButton(
            "Fire",
            InputBinding.FromKey(KeyCode.F),
            InputBinding.FromGamepadButton(GamepadButtons.A, controllerIndex: 1));
        input.PushContext("Gameplay");

        Assert.True(player.MoveNext());
        Assert.Equal(0, player.CurrentFrameIndex);
        Assert.True(player.WasKeyPressed(KeyCode.F));
        Assert.True(player.WasMouseButtonPressed(MouseButton.Right));
        Assert.Equal(new Vector2(12f, 34f), player.MousePosition);
        Assert.Equal(new Vector2(2f, -3f), player.MouseDelta);
        Assert.Equal(1.5f, player.ScrollWheelDelta);
        Assert.Equal(new Vector2(0.25f, -0.5f), player.GetGamepad(1).LeftStick);
        input.Update(player, 0.016f);
        Assert.True(input.IsDown(fire));
        Assert.True(input.WasPressed(fire));

        Assert.True(player.MoveNext());
        Assert.True(player.WasKeyReleased(KeyCode.F));
        Assert.True(player.WasMouseButtonReleased(MouseButton.Right));
        input.Update(player, 0.016f);
        Assert.False(input.IsDown(fire));
        Assert.True(input.WasReleased(fire));
        Assert.False(player.MoveNext());
        Assert.Equal(Vector2.Zero, player.MousePosition);
        Assert.False(player.WasKeyReleased(KeyCode.F));

        recording.CaptureFrame(source);
        recording.CaptureFrame(source);
        Assert.False(player.MoveNext());

        player.Reset();
        Assert.Equal(-1, player.CurrentFrameIndex);
        Assert.False(player.IsKeyDown(KeyCode.F));
        Assert.True(player.MoveNext());
        Assert.True(player.IsKeyDown(KeyCode.F));
        Assert.True(player.MoveNext());
        Assert.False(player.MoveNext());
    }

    [Fact]
    public void InputRecording_WarmedCaptureHasNoPerFrameManagedAllocations()
    {
        var source = new SimulatedInputState();
        var recording = new InputRecording();
        recording.CaptureFrame(source);
        recording.CaptureFrame(source);
        recording.CaptureFrame(source);

        long before = GC.GetAllocatedBytesForCurrentThread();
        recording.CaptureFrame(source);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void InputHostExtensions_RegistersInputManagerServices()
    {
        InputActionId actionId = InputActionId.Invalid;
        using IAibouHost host = AibouHostBuilder.Create()
            .AddInput(input =>
            {
                InputActionMap map = input.CreateActionMap("Gameplay");
                actionId = map.AddButton("Confirm", InputBinding.FromKey(KeyCode.Enter));
                input.PushContext("Gameplay");
            })
            .Build();

        IInputManager service = host.Services.GetRequiredService<IInputManager>();
        InputManager concrete = host.Services.GetRequiredService<InputManager>();
        Assert.Same(service, concrete);
        Assert.True(actionId.IsValid);
        Assert.True(service.TryGetActionId("Confirm", out InputActionId resolved));
        Assert.Equal(actionId, resolved);
    }

    [Fact]
    public void SteadyStateUpdateAndQueries_AllocateZeroBytes()
    {
        var input = new InputManager();
        InputActionMap gameplay = input.CreateActionMap("Gameplay");
        InputActionId move = gameplay.AddAxis2D(
            "Move",
            InputBinding.FromComposite2D(KeyCode.W, KeyCode.S, KeyCode.A, KeyCode.D),
            InputBinding.FromGamepadLeftStick(deadzone: 0.15f));
        InputActionId look = gameplay.AddAxis2D(
            "Look",
            InputBinding.FromMouseDelta(0.5f),
            InputBinding.FromGamepadRightStick(deadzone: 0.15f));
        InputActionId zoom = gameplay.AddAxis1D("Zoom", InputBinding.FromMouseScroll(1f));
        InputActionId jump = gameplay.AddButton(
            "Jump",
            InputBinding.FromKey(KeyCode.Space),
            InputBinding.FromGamepadButton(GamepadButtons.A));
        input.PushContext("Gameplay");

        var sim = new SimulatedInputState();
        sim.PressKey(KeyCode.W);
        sim.PressKey(KeyCode.D);
        sim.SetGamepad(0, new GamepadState(
            connected: true,
            leftStick: new Vector2(0.4f, 0.2f),
            rightStick: new Vector2(-0.3f, 0.5f),
            leftTrigger: 0f,
            rightTrigger: 0.7f,
            buttons: GamepadButtons.A));

        int frame = 0;
        AllocationGate.AssertZeroAllocation(() =>
        {
            sim.NextFrame();
            sim.SetKey(KeyCode.Space, (frame & 1) == 0);
            sim.SetMouseDelta(new Vector2(1.5f, -0.5f));
            sim.SetScrollDelta(0.25f);

            input.Update(sim, 0.016f);

            _ = input.GetState(jump);
            _ = input.IsDown(jump);
            _ = input.WasPressed(jump);
            _ = input.WasReleased(jump);
            _ = input.GetAxis1D(zoom);
            _ = input.GetAxis2D(move);
            _ = input.GetAxis2D(look);
            _ = input.TryGetActionId("Move", out _);
            frame++;
        });
    }
}
