using System.Diagnostics;
using System.Numerics;
using Aibou.Audio;
using Aibou.Audio.Linux;
using Aibou.Audio.Windows;
using Aibou.Content;
using Aibou.Core.Hosting;
#if DEBUG && !AIBOU_PACKAGED
using Aibou.Development;
#endif
using Aibou.Drawing.Software;
using Aibou.Input;
using Aibou.Platform;
using Aibou.Platform.Linux;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Aibou.Surfaces;
using static Aibou.Input.InputBinding;

namespace Bellhop;

static class Program
{
    static void Main(string[] args)
    {
        if (args is ["--bake-pip", var path])
        {
            Puppet.Bake(path);
            return;
        }
        if (args.Contains("--bake-pip"))
        {
            throw new ArgumentException("Usage: --bake-pip <output.glb|output.gltf>");
        }

        if (args.Contains("--rehearse"))
        {
            Rehearsal.Verify();
            return;
        }

        bool isLinux = OperatingSystem.IsLinux();
        bool isWindows = OperatingSystem.IsWindowsVersionAtLeast(10);
        if (!isLinux && !isWindows)
        {
            throw new PlatformNotSupportedException("Bellhop needs Windows 10+ or Linux.");
        }

        bool smoke = args.Contains("--smoke");
        bool useVulkan = isLinux || args.Contains("--vulkan");
        bool verifyShaders = smoke && args.Contains("--verify-shaders");
        string spirvArchivePath = Path.Combine(AppContext.BaseDirectory, "shaders-spirv.bin");
        bool captureSpirv = useVulkan && smoke && args.Contains("--capture-spirv");
        if (verifyShaders && captureSpirv)
        {
            throw new ArgumentException("Choose either --capture-spirv or --verify-shaders.");
        }
        ShaderVariantArchive? shaders = null;
        if (useVulkan)
        {
            if (captureSpirv)
            {
                shaders = ShaderVariantArchive.Capture("spirv", new SpirvDxcShaderCompiler());
            }
            else if (verifyShaders)
            {
                shaders = ShaderVariantArchive.OpenForVerification("spirv", File.ReadAllBytes(spirvArchivePath));
            }
            else if (File.Exists(spirvArchivePath))
            {
                shaders = ShaderVariantArchive.Open("spirv", File.ReadAllBytes(spirvArchivePath));
            }
        }
#if AIBOU_PACKAGED
        string archivePath = Path.Combine(AppContext.BaseDirectory, "shaders.bin");
        bool capture = !useVulkan && smoke && args.Contains("--capture-shaders");
        if (capture && verifyShaders)
        {
            throw new ArgumentException("Choose either --capture-shaders or --verify-shaders.");
        }
        if (!useVulkan && isWindows)
        {
            shaders = capture
                ? ShaderVariantArchive.Capture("dxil", new DxcShaderCompiler())
                : verifyShaders
                    ? ShaderVariantArchive.OpenForVerification("dxil", File.ReadAllBytes(archivePath))
                    : ShaderVariantArchive.Open("dxil", File.ReadAllBytes(archivePath));
        }
#endif
        bool windowed = !smoke || args.Contains("--window");
        const uint width = 1280, height = 720;
        var builder = AibouHostBuilder.Create();
#if DEBUG && !AIBOU_PACKAGED
        builder.AddDevelopmentHotReload(o => o.OnReloadError = Console.Error.WriteLine);
#endif
        if (windowed)
        {
            if (isLinux)
            {
                builder.UseLinuxPlatform(o =>
                {
                    o.Title = "BELLHOP!  •  The Last Wake-Up Call     |     Hotel Hush";
                    o.Width = width;
                    o.Height = height;
                    o.Resizable = true;
                });
            }
            else if (isWindows)
            {
                builder.UseWindowsPlatform(o =>
                {
                    o.Title = "BELLHOP!  •  The Last Wake-Up Call     |     Hotel Hush";
                    o.Width = width;
                    o.Height = height;
                    o.Resizable = false;
                });
            }
        }

        if (useVulkan)
        {
            builder.UseVulkanRhi((o, sp) =>
            {
                o.ShaderCompiler = shaders;
                o.InitialWidth = width;
                o.InitialHeight = height;
                if (isLinux && sp.GetService<IWindow>() is LinuxWindow linuxWindow)
                {
                    o.AdditionalInstanceExtensions = linuxWindow.GetRequiredVulkanInstanceExtensions();
                    o.SurfaceFactory = linuxWindow.CreateVulkanSurface;
                }
                if (args.Contains("--software"))
                {
                    o.AdapterPreference = RhiAdapterPreference.Software;
                }
            });
        }
        else if (OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            builder.UseD3D12Rhi(o =>
            {
                if (!OperatingSystem.IsWindowsVersionAtLeast(10))
                {
                    return;
                }
                o.ShaderCompiler = shaders;
                o.InitialWidth = width;
                o.InitialHeight = height;
                if (args.Contains("--software"))
                {
                    o.AdapterPreference = RhiAdapterPreference.Software;
                }
            });
        }

        if (isLinux)
        {
            builder.UseLinuxAudio(48);
        }
        else if (isWindows)
        {
            builder.UseWindowsAudio(48);
        }

        using var host = builder
            .UseSoftwareDrawing()
            .AddContentSystem(o => o.ContentRoot = AppContext.BaseDirectory)
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.EnableTemporalJitter = false;
                o.EnableSky = false;
                o.EnableProbeGi = false;
                o.EnableSsao = false;
                o.EnableClusteredLighting = true;
                o.MaxShadowedSpotLights = 0;
                o.ShadowDistance = 43;
                o.EnableBloom = true;
                o.EnableFxaa = true;
                o.EnableScreenSpaceOutlines = true;
            })
            .AddUiOverlay()
            .Build();
        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var platform = host.Services.GetService<IPlatformSubsystem>();
        if (platform != null)
        {
            rhi.ConfigureSwapChain(platform.Window.NativeHandle, platform.Window.Width, platform.Window.Height);
        }

        var stage = new Hotel(renderer, host.Services.GetRequiredService<ContentManager>());
        var ui = host.Services.GetRequiredService<UiOverlayPass>();
        var surfaces = host.Services.GetRequiredService<IDrawingSurfaceFactory>();
        using var bill = new Playbill(ui, rhi, surfaces);
        var orchestra = new Orchestra(host.Services.GetRequiredService<IAudioDevice>());
        var game = new Shift { Play = orchestra.Play };
        var keys = new Controls();
        bool hasAudioEndpoint = (isWindows && host.Services.GetService<XAudio2AudioDevice>()?.HasAudioEndpoint == true)
            || (isLinux && host.Services.GetService<LinuxAudioDevice>() is not null);
        Console.WriteLine($"Hotel Hush | {rhi.BackendName} on {rhi.Capabilities.AdapterName} | " +
            $"Audio endpoint: {hasAudioEndpoint}");

        void Frame(float dt, bool mute)
        {
            orchestra.Update(game, mute);
            stage.Draw(game, dt);
            bill.Draw(game, keys.Pad, renderer.Options.Width);
            host.Tick(dt);
        }

        try
        {
            if (smoke)
            {
                int frames = 0;
                Frame(1f / 60, true);
                void CheckImage()
                {
                    if (windowed)
                    {
                        return;
                    }

                    if (verifyShaders)
                    {
                        return;
                    }

                    rhi.WaitIdle();
                    byte[] image = new byte[width * height * 4];
                    if (!rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), image, out uint w, out uint h) ||
                        w != width || h != height || image.Distinct().Count() < 32)
                    {
                        throw new InvalidOperationException($"Missing or flat {rhi.BackendName} image.");
                    }
                }
                CheckImage();
                Rehearsal.Run(game, true, () =>
                {
                    Frame(.05f, false);
                    frames++;
                    if (ui.QuadsDrawnLastFrame == 0 || renderer.DrawCallsLastFrame == 0 || renderer.DrawsDroppedLastFrame > 0)
                    {
                        throw new InvalidOperationException("Missing stage or HUD.");
                    }

                    if (game.Locked && game.Note == 0)
                    {
                        CheckImage();
                    }
                });
                CheckImage();
                Console.WriteLine($"{rhi.BackendName} smoke passed, {frames + 1} frames. Final draws: {renderer.DrawCallsLastFrame} + {ui.QuadsDrawnLastFrame} UI quads.");
                if (verifyShaders)
                {
                    shaders?.ThrowIfMissingVariants();
                    Console.WriteLine("Shader archive verification passed.");
                }
                if (captureSpirv && shaders is not null)
                {
                    File.WriteAllBytes(spirvArchivePath, shaders.ToArray());
                    Console.WriteLine($"Captured SPIR-V shader archive: {spirvArchivePath} ({new FileInfo(spirvArchivePath).Length:N0} bytes)");
                }
#if AIBOU_PACKAGED
                if (capture)
                {
                    File.WriteAllBytes(archivePath, shaders!.ToArray());
                }
#endif
                return;
            }
            var clock = Stopwatch.StartNew();
            double last = 0;
            while (!platform!.Window.IsClosing)
            {
                double now = clock.Elapsed.TotalSeconds;
                float dt = (float)Math.Clamp(now - last, .0001, .05);
                last = now;
                if (platform.Window.TryConsumeResize(out uint w, out uint h) && w > 0 && h > 0)
                {
                    renderer.Resize(w, h);
                }

                var source = platform.Input;
                if (source.WasKeyPressed(KeyCode.Escape) ||
                    source.GetGamepad().IsPressed(GamepadButtons.Back | GamepadButtons.Start))
                {
                    break;
                }

                var orders = keys.Read(source, renderer.Scene.Camera, game.Player, dt);
                if (!platform.Window.HasFocus)
                {
                    if (game.Playing)
                    {
                        game.Paused = true;
                    }

                    orders = default;
                }
                bool toggleSound = source.WasKeyPressed(KeyCode.M) || game.Playing && keys.Pad && orders.Alternate;
                game.Step(dt, orders);
                Frame(dt, toggleSound);
            }
        }
        catch (Exception) when (verifyShaders && shaders is not null && shaders.MissingVariants.Count > 0)
        {
            shaders.ThrowIfMissingVariants();
            throw;
        }
        finally { rhi.WaitIdle(); }
    }
}

sealed class Controls
{
    readonly InputManager input = new();
    readonly InputActionId move, aim, toss, jump, dash, accept, alternate, pause, restart;
    public bool Pad => input.ActiveDeviceKind == InputDeviceKind.Gamepad;

    public Controls()
    {
        var map = input.CreateActionMap("Lobby");
        move = map.AddAxis2D("Walk", FromComposite2D(KeyCode.W, KeyCode.S, KeyCode.A, KeyCode.D),
            FromComposite2D(KeyCode.Up, KeyCode.Down, KeyCode.Left, KeyCode.Right), FromGamepadLeftStick(.035f));
        aim = map.AddAxis2D("Aim", FromGamepadRightStick(.065f));
        toss = map.AddButton("Toss", FromMouseButton(MouseButton.Left), FromKey(KeyCode.J),
            FromGamepadButton(GamepadButtons.X), FromGamepadTrigger(left: false, threshold: .25f));
        jump = map.AddButton("Hop", FromKey(KeyCode.Space), FromGamepadButton(GamepadButtons.A));
        dash = map.AddButton("Dash", FromMouseButton(MouseButton.Right), FromKey(KeyCode.Shift),
            FromGamepadButton(GamepadButtons.B), FromGamepadButton(GamepadButtons.RightShoulder));
        accept = map.AddButton("Check in", FromKey(KeyCode.Enter), FromGamepadButton(GamepadButtons.A));
        alternate = map.AddButton("Charge", FromKey(KeyCode.F), FromGamepadButton(GamepadButtons.Y));
        pause = map.AddButton("Pause", FromKey(KeyCode.P), FromGamepadButton(GamepadButtons.Start));
        restart = map.AddButton("Restart", FromKey(KeyCode.R), FromGamepadButton(GamepadButtons.Back));
        input.PushContext("Lobby");
    }

    public Orders Read(IInputState source, CameraState camera, Vector2 player, float dt)
    {
        input.Update(source, dt);
        Vector2 ground = new(1, -1);
        Vector2 pointing = input.GetAxis2D(aim) * ground;
        if (!Pad && !source.IsKeyDown(KeyCode.J) && Matrix4x4.Invert(camera.UnjitteredViewProjectionMatrix, out var inv))
        {
            var cursor = source.MousePosition / new Vector2(camera.ViewportWidth, camera.ViewportHeight);
            Vector4 p = Vector4.Transform(new Vector4(cursor * new Vector2(2, -2) + new Vector2(-1, 1), .5f, 1), inv);
            Vector3 ray = new Vector3(p.X, p.Y, p.Z) / p.W - camera.Position;
            if (ray.Y < 0)
            {
                var hit = camera.Position + ray * ((.95f - camera.Position.Y) / ray.Y);
                pointing = new Vector2(hit.X, hit.Z) - player;
            }
        }
        return new(input.GetAxis2D(move) * ground, pointing, input.IsDown(toss), input.WasPressed(toss),
            input.WasPressed(jump), input.WasPressed(dash), input.WasPressed(accept), input.WasPressed(alternate),
            input.WasPressed(pause), input.WasPressed(restart));
    }
}
