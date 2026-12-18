using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Aibou.Audio;
using Aibou.Audio.Linux;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Platform.Linux;
using Xunit;

namespace Aibou.UnitTests;

public sealed class LinuxPlatformAndAudioTests
{
    [Fact]
    public void UseLinuxPlatform_RegistersSubsystemWindowAndInput()
    {
        var builder = AibouHostBuilder.Create();
        Assert.Same(builder, builder.UseLinuxPlatform(options => options.Title = "Linux test"));

        using IAibouHost host = builder.Build();
        LinuxPlatformSubsystem subsystem = host.Services.GetRequiredService<LinuxPlatformSubsystem>();
        Assert.Same(subsystem, host.Services.GetRequiredService<IPlatformSubsystem>());
        Assert.Same(subsystem.Window, host.Services.GetRequiredService<IWindow>());
        Assert.Same(subsystem.Input, host.Services.GetRequiredService<IInputState>());
        Assert.Equal(-100, subsystem.ExecutionOrder);
    }

    [Fact]
    public void UseLinuxAudio_RegistersDeviceAndSubsystem()
    {
        var builder = AibouHostBuilder.Create();
        Assert.Same(builder, builder.UseLinuxAudio(maxVoices: 8));

        using IAibouHost host = builder.Build();
        LinuxAudioDevice device = host.Services.GetRequiredService<LinuxAudioDevice>();
        Assert.Same(device, host.Services.GetRequiredService<IAudioDevice>());
        Assert.Equal(80, device.ExecutionOrder);
        Assert.Equal(1.0f, device.MasterVolume);
    }

    [Theory]
    [InlineData(4, KeyCode.A)]
    [InlineData(29, KeyCode.Z)]
    [InlineData(30, KeyCode.D1)]
    [InlineData(39, KeyCode.D0)]
    [InlineData(40, KeyCode.Enter)]
    [InlineData(41, KeyCode.Escape)]
    [InlineData(69, KeyCode.F12)]
    [InlineData(82, KeyCode.Up)]
    [InlineData(224, KeyCode.Control)]
    [InlineData(225, KeyCode.Shift)]
    [InlineData(226, KeyCode.Alt)]
    public void SdlScancodes_MapToEngineKeyCodes(int scancode, KeyCode expected)
    {
        Assert.Equal(expected, LinuxInputState.MapScancode(scancode));
    }

    [Theory]
    [InlineData(0, GamepadButtons.A)]
    [InlineData(1, GamepadButtons.B)]
    [InlineData(2, GamepadButtons.X)]
    [InlineData(3, GamepadButtons.Y)]
    [InlineData(4, GamepadButtons.Back)]
    [InlineData(6, GamepadButtons.Start)]
    [InlineData(7, GamepadButtons.LeftThumb)]
    [InlineData(8, GamepadButtons.RightThumb)]
    [InlineData(9, GamepadButtons.LeftShoulder)]
    [InlineData(10, GamepadButtons.RightShoulder)]
    [InlineData(11, GamepadButtons.DPadUp)]
    [InlineData(12, GamepadButtons.DPadDown)]
    [InlineData(13, GamepadButtons.DPadLeft)]
    [InlineData(14, GamepadButtons.DPadRight)]
    public void SdlGamepadButtons_MapToEngineFlags(int button, GamepadButtons expected)
    {
        Assert.Equal(expected, LinuxInputState.MapGamepadButton(button));
    }

    [Fact]
    public void StickNormalizationUsesPositiveUpCoordinatesAndWindowsDeadzone()
    {
        Assert.Equal(0.0f, LinuxInputState.NormalizeStickAxis(0));
        Assert.Equal(0.0f, LinuxInputState.NormalizeStickAxis(7849));
        Assert.Equal(1.0f, LinuxInputState.NormalizeStickAxis(short.MaxValue));
        Assert.Equal(1.0f, LinuxInputState.NormalizeStickAxis(short.MinValue, invert: true));
        Assert.Equal(-1.0f, LinuxInputState.NormalizeStickAxis(short.MinValue));
    }

    [Fact]
    [UnconditionalSuppressMessage("Aot", "IL3050", Justification = "The test intentionally inspects a private native-layout struct by reflection; the test assembly is not NativeAOT compiled.")]
    public void SdlEventUnion_UsesSdl3FieldOffsets()
    {
        Type eventType = typeof(LinuxWindow).Assembly.GetType("Aibou.Platform.Linux.Sdl3Native+Event", throwOnError: true)!;

        Assert.Equal(128, Marshal.SizeOf(eventType));
        Assert.Equal(0, Marshal.OffsetOf(eventType, "Type").ToInt32());
        Assert.Equal(8, Marshal.OffsetOf(eventType, "Timestamp").ToInt32());
        Assert.Equal(16, Marshal.OffsetOf(eventType, "WindowId").ToInt32());
        Assert.Equal(20, Marshal.OffsetOf(eventType, "Data1").ToInt32());
        Assert.Equal(24, Marshal.OffsetOf(eventType, "Data2").ToInt32());
        Assert.Equal(24, Marshal.OffsetOf(eventType, "Scancode").ToInt32());
        Assert.Equal(28, Marshal.OffsetOf(eventType, "Keycode").ToInt32());
        Assert.Equal(28, Marshal.OffsetOf(eventType, "X").ToInt32());
        Assert.Equal(32, Marshal.OffsetOf(eventType, "Y").ToInt32());
        Assert.Equal(36, Marshal.OffsetOf(eventType, "Xrel").ToInt32());
        Assert.Equal(40, Marshal.OffsetOf(eventType, "Yrel").ToInt32());
    }

    [Fact]
    public void MissingLinuxSdlLibraryIsGracefulOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var input = new LinuxInputState();
        using var platform = new LinuxPlatformSubsystem(new WindowOptions());
        Assert.Equal(nint.Zero, platform.Window.NativeHandle);
        Assert.True(platform.Window.PumpEvents());

        var builder = AibouHostBuilder.Create();
        builder.UseLinuxAudio();
        using IAibouHost host = builder.Build();
        LinuxAudioDevice audio = host.Services.GetRequiredService<LinuxAudioDevice>();
        audio.Initialize(host.Services);
        Assert.False(audio.HasAudioEndpoint);
    }
}
