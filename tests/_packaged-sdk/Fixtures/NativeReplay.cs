using System.Diagnostics;
using System.Text.Json;
using Aibou.Content.Compression;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.RHI;
using PackagedSdkReplay.Library;
#if REPLAY_D3D12
using Aibou.RHI.D3D12;
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]
#elif REPLAY_VULKAN
using Aibou.RHI.Vulkan;
#else
#error Set ReplayBackend to D3D12 or Vulkan.
#endif

const uint width = 64;
const uint height = 64;
string contentRoot = Path.Combine(AppContext.BaseDirectory, "Content");
using var content = new MultiPakContentProvider(contentRoot, PakCompressionCodecs.CreateRegistry());
using Stream archiveStream = await content.OpenReadAsync("pak://Shaders/shaders.bin");
using var archiveBuffer = new MemoryStream();
await archiveStream.CopyToAsync(archiveBuffer);
byte[] archiveBytes = archiveBuffer.ToArray();
string format =
#if REPLAY_D3D12
    "dxil";
#else
    "spirv";
#endif

var archive = ShaderVariantArchive.Open(format, archiveBytes);
AibouHostBuilder builder = AibouHostBuilder.Create();
#if REPLAY_D3D12
builder.UseD3D12RHI(options =>
{
    options.InitialWidth = width;
    options.InitialHeight = height;
    options.AdapterPreference = RHIAdapterPreference.Software;
    options.ShaderCompiler = null;
});
#elif REPLAY_VULKAN
builder.UseVulkanRHI(options =>
{
    options.InitialWidth = width;
    options.InitialHeight = height;
    options.ShaderCompiler = null;
});
#endif

builder.UsePackagedShaderArchive(archiveBytes)
    .AddRenderGraph(options =>
    {
        options.Width = width;
        options.Height = height;
        options.UseDefault3DPasses = false;
        options.ClearColor = new Color4(0.04f, 0.07f, 0.12f, 1f);
    })
    .AddUiOverlay();

using IAibouHost host = builder.Build();
host.Start();
IRHIDevice device = host.Services.GetRequiredService<IRHIDevice>();
var ink = PaintedOutlineShader.Module.CompileGraphicsProgram(
    device, host.Services.GetRequiredService<IShaderCompiler>(), PaintedOutlineShader.Programs.Ink);
if (ink.VertexShader.Bytecode.Length == 0 || ink.PixelShader.Bytecode.Length == 0)
{
    throw new InvalidOperationException("The packaged shader library program did not resolve.");
}
RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
UiOverlayPass overlay = host.Services.GetRequiredService<UiOverlayPass>();
overlay.Warmup(renderer);

long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
var elapsed = Stopwatch.StartNew();
for (int frame = 0; frame < 3; frame++)
{
    overlay.DrawRect(new System.Numerics.Vector2(8, 8), new System.Numerics.Vector2(40, 40), new Color4(0.1f, 0.8f, 0.3f, 1f));
    host.Tick(1.0 / 60.0);
}
elapsed.Stop();
long allocations = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
device.WaitIdle();
AibouRunCheckResult[] checks = host.Services.GetServices<IAibouRunCheck>()
    .Select(check => check.Verify())
    .ToArray();
if (checks.Length == 0 || checks.Any(check => !check.Passed))
{
    throw new InvalidOperationException(
        $"Compiler-free replay failed: {string.Join("; ", checks.Select(check => check.Detail))}");
}

#if REPLAY_D3D12
string runner = "windows-d3d12";
#elif REPLAY_VULKAN
string runner = OperatingSystem.IsWindows() ? "windows-vulkan" : "linux-vulkan";
#endif
int pipelineCount = overlay.QuadsDrawnLastFrame > 0 ? 1 : 0;
string resultPath = Environment.GetEnvironmentVariable("AIBOU_REPLAY_RESULT")
    ?? Path.Combine(AppContext.BaseDirectory, "replay-result.json");
await using (FileStream resultStream = File.Create(resultPath))
{
    using var writer = new Utf8JsonWriter(resultStream);
    writer.WriteStartObject();
    writer.WriteNumber("formatVersion", 1);
    writer.WriteString("runner", runner);
    writer.WriteString("backend", device.BackendName);
    writer.WriteNumber("archiveBytes", archiveBytes.LongLength);
    writer.WriteNumber("variantCount", archive.VariantIdentities.Count);
    writer.WriteNumber("pipelineCount", pipelineCount);
    writer.WriteNumber("allocationsBytes", allocations);
    writer.WriteNumber("replayMilliseconds", elapsed.Elapsed.TotalMilliseconds);
    writer.WriteString("firstPixel", checks[0].FirstPixel);
    writer.WriteStartArray("checks");
    foreach (AibouRunCheckResult check in checks)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("passed", check.Passed);
        writer.WriteString("detail", check.Detail);
        writer.WriteString("firstPixel", check.FirstPixel);
        writer.WriteEndObject();
    }
    writer.WriteEndArray();
    writer.WriteEndObject();
    await writer.FlushAsync();
}
Console.WriteLine($"Compiler-free {runner} replay passed: {device.BackendName}, {pipelineCount} pipeline(s).");
