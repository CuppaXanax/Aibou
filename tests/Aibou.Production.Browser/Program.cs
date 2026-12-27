using System.Net;
using System.Numerics;
using System.Runtime.InteropServices.JavaScript;
using Aibou.Animation.MotionCapture;
using Aibou.Animation.Vector;
using Aibou.Cinematics.Vector.Movie;
using Aibou.Core.Time;
using Aibou.Drawing.Software;
using Aibou.Plugin.FFmpeg;
using Aibou.IntegrationTests;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;

[System.Runtime.Versioning.SupportedOSPlatform("browser")]
public static partial class ProductionProbe
{
    public static void Main() { }

    [JSExport]
    public static async Task CheckCapabilities()
    {
        if (!OperatingSystem.IsBrowser() || FfmpegMediaBackend.IsSupported)
        {
            throw new InvalidOperationException("Expected an unsupported browser process backend.");
        }

        try
        {
            await new FfmpegMediaBackend().GetCapabilitiesAsync();
            throw new InvalidOperationException("Browser codec discovery reported success.");
        }
        catch (PlatformNotSupportedException)
        {
            // The desktop process provider must reject capability discovery.
        }

        var draft = new VectorDocument
        {
            Width = 4, Height = 4,
            Symbols = [new() { Id = "face", Layers = [new() { Id = "eye", Cels =
                [new() { Id = "open", Path = "M0 0H4V4H0Z" }, new() { Id = "blink", Frame = 1 }] }] }],
            Shots = [new() { Id = "cut", Symbol = "face", Frames = 2 }]
        };
        var player = new VectorDocumentPlayer(VectorDocument.Deserialize(draft.Serialize()));
        using var device = new SoftwareDrawingDevice();
        using var target = (SoftwareDrawingTarget)device.CreateTarget(4, 4);
        foreach (int index in new[] { 0, 1, 0 })
        {
            using (var canvas = target.CreateCanvas())
            {
                canvas.Clear(Aibou.Drawing.DrawingColor.Transparent);
                player.Draw(canvas, "cut", index);
            }
            if (target.Image.Buffer.Span[23] != (index == 0 ? 255 : 0))
            {
                throw new InvalidOperationException("Document exposure seek failed.");
            }
        }
        try
        {
            VectorMovieExport.Render(draft, ".", "output", player.Draw);
            throw new InvalidOperationException("Browser process encoding reported success.");
        }
        catch (PlatformNotSupportedException)
        {
            // Playback works in the browser; desktop process encoding does not.
        }

        FrameRate rate = new(60);
        await using var receiver = new UdpMotionCaptureReceiver(new IPEndPoint(IPAddress.Loopback, 0),
            "actor", "device", 0, new CaptureClockMapping("device", 0, rate, 0), rate, 2, rate, static () => 0);
        try
        {
            await receiver.RunAsync();
        }
        catch (PlatformNotSupportedException)
        {
            return;
        }

        throw new InvalidOperationException("Browser raw UDP capture reported success.");
    }

    [JSExport]
    public static async Task CheckWebGpuShaderContracts()
    {
        var bridge = new BrowserWebGpuBridge();
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            Bridge = bridge,
            CanvasElementId = "aibou-gpu-canvas",
            InitialWidth = 1,
            InitialHeight = 1,
        });

        var compiler = new PrecompiledWgslShaderCompiler();
        CompiledGraphicsShaderProgram compiled = ShaderBindingProbe.Module.CompileGraphicsProgram(
            device, compiler, ShaderBindingProbe.Pass);
        RHIGraphicsPipelineDesc pipelineDesc = new()
        {
            VertexShaderBytecode = compiled.VertexShader.Bytecode,
            PixelShaderBytecode = compiled.PixelShader.Bytecode,
            VertexEntryPoint = compiled.VertexEntryPoint,
            PixelEntryPoint = compiled.PixelEntryPoint,
            ShaderLayout = ShaderBindingProbe.Module.CreateShaderLayout(ShaderBindingProbe.Pass),
            ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm],
            DepthTargetFormat = RHIFormat.Unknown,
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
        };
        var pipeline = ShaderPipelineFactory.CreateGraphics(
            device, compiler, ShaderBindingProbe.Module, ShaderBindingProbe.Pass,
            state => state with
            {
                ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm],
                DepthMode = RHIDepthMode.Disabled,
                CullMode = RHICullMode.None,
            });

        bool invalidLayoutRejected = false;
        try
        {
            device.CreateGraphicsPipeline(pipelineDesc with
            {
                ShaderLayout = new RHIShaderLayout(new RHIShaderBinding(
                    4, 0, RHIBindingKind.UniformBuffer, RHIBindingVisibility.Fragment, ByteSize: 16)),
            });
        }
        catch (Exception)
        {
            invalidLayoutRejected = true;
        }
        if (!invalidLayoutRejected)
        {
            throw new InvalidOperationException("WebGPU accepted an out-of-range bind group layout.");
        }

        var target = device.CreateTexture(new RHITextureDesc(
            1, 1, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget, DebugName: "ShaderContractReadback"));
        device.BeginFrame();
        IRHICommandList commands = device.AcquireCommandList();
        commands.SetRenderTargets([target]);
        commands.SetPipeline(pipeline);
        var data = new ShaderBindingProbe.Payload
        {
            First = new Float4(0.25f, 0f, 0f, 0f),
            Middle = new Float4(0f, 0.5f, 0f, 0f),
            Last = new Float4(0f, 0f, 0.75f, 1f),
        };
        ShaderBindingProbe.Bindings.SetData(commands, in data);
        commands.DrawInstanced(3);
        device.Submit(commands);
        device.Present();

        uint color = await BrowserWebGpuBridge.ReadTexturePixelAsync(target.Value, 0, 0);
        if (color != 0xFFBF8040)
        {
            throw new InvalidOperationException($"WebGPU shader contract readback was 0x{color:X8}, expected 0xFFBF8040.");
        }
    }

    [JSExport]
    public static string Raster(int offset)
    {
        using var svg = new StreamReader(typeof(ProductionProbe).Assembly.GetManifestResourceStream("GoldenPath.svg")!);
        var symbol = VectorSvgImporter.Import(svg.ReadToEnd(), "painting");
        var movie = new VectorMovie([symbol]);
        using var device = new SoftwareDrawingDevice();
        using var target = (SoftwareDrawingTarget)device.CreateTarget(96, 64);
        using (var canvas = target.CreateCanvas())
        {
            movie.Draw("painting", canvas, offset / 24f, new Vector2(offset, 0));
        }

        return Convert.ToBase64String(target.Image.Buffer.Span);
    }
}
