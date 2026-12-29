using System.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Input;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.Shaders;
using static System.MathF;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]
namespace MarshallDemo;

static class Program
{
    public const int Width = 1080, Height = 1080;
    const string Take = "artifacts/Reveal/Marshall";
    static float Ease(float x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }

    static bool Pick(float x, float y) => Marshall.Trace(new Float3(x, y, 3f)) >= 0f;

    static void Main(string[] args)
    {
        bool capture = args.Contains("--capture");
        bool clean = args.Contains("--clean");
        if (capture)
        {
            Puppet.Verify();
        }
        var builder = AibouHostBuilder.Create();
        if (!capture)
        {
            builder.UseWindowsPlatform(o =>
            {
                o.Title = "Marshall the Marshmallow | Click to bounce | B body | R rig";
                o.Width = Width;
                o.Height = Height;
                o.Resizable = false;
            });
        }
        using var host = builder.UseD3D12RHI(o =>
        {
            o.InitialWidth = Width;
            o.InitialHeight = Height;
        }).AddRenderGraph(o =>
        {
            o.Width = Width;
            o.Height = Height;
            o.VSync = !capture;
        }).AddRenderPass(sp => new MarshallPass(sp.GetRequiredService<IRHIDevice>(), sp.GetRequiredService<IShaderCompiler>())).Build();
        host.Start();
        var device = host.Services.GetRequiredService<IRHIDevice>();
        var platform = host.Services.GetService<IPlatformSubsystem>();
        string folder = clean ? Take + "-clean" : Take;
        if (capture)
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            device.ConfigureSwapChain(platform!.Window.NativeHandle, Width, Height);
        }
        var timer = Stopwatch.StartNew();
        float last = 0, bounce = -10;
        int hits = 0;
        bool rig = false, body = true;
        try
        {
            for (int f = 0; capture ? f < Puppet.Frames : !platform!.Window.IsClosing && !platform.Input.WasKeyPressed(KeyCode.Escape); f++)
            {
                if (!capture && platform!.Input.WasKeyPressed(KeyCode.Space))
                {
                    timer.Restart();
                    last = 0;
                    bounce = -10;
                    body = true;
                    rig = false;
                }
                float t = capture ? f / 30f : (float)timer.Elapsed.TotalSeconds;
                float dt = capture ? 1f / 30 : Math.Clamp(t - last, .001f, .05f);
                last = t;
                float at = t - bounce;
                float jump = Math.Clamp((at - .115f) / .71f, 0, 1);
                float height = 3.64f * jump * (1 - jump);
                float squash = .23f * Exp(-Pow((at - .09f) * 21, 2)) + .22f * Exp(-Pow((at - .84f) * 19, 2));
                float stretch = 1 + .022f * Sin(t * 5) + .12f * Sin(PI * jump) - squash;
                float turn = -.52f * Sin(t * 2.6f) * (1 - Ease((t - 2) / 1.2f)) + .16f * Sin(t * 3);
                float eyes = 1 - Exp(-Pow((t % 2.7f - .55f) * 18f, 2)) - squash * 3.9f;
                float size = Ease((t - .12f) * 1.4f);
                float round = .186f * Ease((t - 1) * 2.5f);
                float x = -.12f + 1.58f * (1 - Ease((t - 3.45f) * 1.45f));
                float y = -.31f - .79f * (1 - Ease((t - 3.45f) * 1.45f));
                if (!capture)
                {
                    x = (platform!.Input.MousePosition.X / Width - .5f) * 3.18f;
                    y = (.5f - platform.Input.MousePosition.Y / Height) * 3.18f;
                    turn = Math.Clamp(x * .42f, -.56f, .56f);
                }
                Marshall.C.Motion = new(height, stretch, turn, Math.Clamp(eyes, .02f, 1));
                Marshall.C.Build = new(.01f + .77f * size - round, round, Ease((t - 2.13f) * 3), -1f + 2 * Ease((t - 1.33f) * 1.45f));
                float macro = capture ? Ease((t - 1.52f) * 1.85f) * (1 - Ease((t - 2.55f) * 1.36f)) : 0;
                Marshall.C.Lens = new(1f - .68f * macro, -.17f * macro, -.29f * macro, 0f);
                bool click = capture ? f == 126 || f == 165 : platform!.Input.WasMouseButtonPressed(MouseButton.Left);
                if (!capture && platform!.Input.WasKeyPressed(KeyCode.B))
                {
                    body = !body;
                    rig = false;
                }
                if (!capture && body && platform!.Input.WasKeyPressed(KeyCode.R))
                {
                    rig = !rig;
                }
                Puppet.Animate(t, capture, body, rig, !capture && platform!.Input.IsMouseButtonDown(MouseButton.Left), x, y);
                float pointerX = x * Marshall.C.Lens.x + Marshall.C.Lens.y;
                float pointerY = y * Marshall.C.Lens.x + Marshall.C.Lens.z;
                if (clean && capture)
                {
                    Marshall.C.Rig.y = 0;
                }
                if (click && !rig && Pick(pointerX, pointerY))
                {
                    hits++;
                    bounce = t;
                    at = 0;
                }
                float opacity = capture ? Ease((t - 3.48f) * 5) * (1 - Ease((t - 5.55f) * 4)) : 0;
                Marshall.C.Pointer = new(x, y, .065f + .22f * Ease(at * 5) * (1 - Ease((at - .2f) * 5)), opacity);
                host.Tick(dt);
                if (!capture)
                {
                    continue;
                }
                if (!GameTestVisualCapture.TryCaptureBackBuffer(device, out var shot) || shot == null)
                {
                    throw new InvalidOperationException();
                }
                File.WriteAllBytes($"{folder}/{f:D3}.rgba", shot.RgbaPixels);
            }
            if (capture && (hits != 2 || Pick(1.5f, 1.5f)))
            {
                throw new InvalidOperationException("SDF hit test failed");
            }
            Console.WriteLine($"{device.BackendName}: {hits} hits");
        }
        finally { device.WaitIdle(); }
    }
}
