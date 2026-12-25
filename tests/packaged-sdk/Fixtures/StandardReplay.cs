using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Aibou.Content;
using Aibou.Content.Compression;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rhi;
using PackagedSdkReplay;
#if REPLAY_D3D12
using Aibou.Rhi.D3D12;
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]
#elif REPLAY_VULKAN
using Aibou.Rhi.Vulkan;
#else
#error Set ReplayBackend to D3D12 or Vulkan.
#endif

const int width = StandardScene.Width;
const int height = StandardScene.Height;
string contentRoot = Path.Combine(AppContext.BaseDirectory, "Content");
using var contentProvider = new MultiPakContentProvider(contentRoot, PakCompressionCodecs.CreateRegistry());
using Stream archiveStream = await contentProvider.OpenReadAsync("pak://Shaders/shaders.bin");
using var archiveBuffer = new MemoryStream();
await archiveStream.CopyToAsync(archiveBuffer);
byte[] archiveBytes = archiveBuffer.ToArray();
#if REPLAY_D3D12
const string archiveFormat = "dxil";
#else
const string archiveFormat = "spirv";
#endif
ShaderVariantArchive archive = ShaderVariantArchive.Open(archiveFormat, archiveBytes);
if (!archive.IsPackaged || archive.VariantIdentities.Count == 0)
{
    throw new InvalidOperationException("Standard acceptance rejected: cooked shader archive is empty or not compiler-free.");
}

var builder = AibouHostBuilder.Create();
#if REPLAY_D3D12
builder.UseD3D12Rhi(options =>
{
    options.InitialWidth = width;
    options.InitialHeight = height;
    options.AdapterPreference = RhiAdapterPreference.Default;
    options.ShaderCompiler = null;
});
#else
builder.UseVulkanRhi(options =>
{
    options.InitialWidth = width;
    options.InitialHeight = height;
    options.ShaderCompiler = null;
});
#endif

using IAibouHost host = builder
    .UsePackagedShaderArchive(archiveBytes)
    .AddContentSystem()
    .AddStandard3DRenderer(options =>
    {
        options.Width = width;
        options.Height = height;
        options.ClearColor = new Color4(0.015f, 0.02f, 0.04f, 1);
        options.EnableTemporalJitter = false;
        options.EnableSky = false;
        options.EnableSsao = false;
        options.EnableProbeGi = false;
        options.MaxShadowedSpotLights = 0;
        options.MaxShadowedPointLights = 0;
        options.EnableRayQueries = false;
        options.EnablePathTracing = false;
        options.EnableRayTracedShadows = false;
        options.EnableRayTracedReflections = false;
    })
    .Build();
host.Start();
RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
var content = host.Services.GetRequiredService<Aibou.Content.IContentManager>();
var device = host.Services.GetRequiredService<IRhiDevice>();
if (device.Capabilities.IsSoftwareAdapter || string.IsNullOrWhiteSpace(device.Capabilities.AdapterName))
{
    throw new InvalidOperationException($"Standard acceptance requires identifiable hardware, got '{device.Capabilities.AdapterName}'.");
}
StandardScene.Initialize(renderer, content);
string profileJson = StandardScene.GetProfileJson(renderer, archive, archiveBytes.LongLength);

for (int i = 0; i < 8; i++)
{
    host.Tick(1d / 60);
}
byte[] baseline = ReadFrame(device);
StandardScene.SetChangedLighting(changed: true);
for (int i = 0; i < 8; i++)
{
    host.Tick(1d / 60);
}
byte[] changed = ReadFrame(device);
var difference = MeasureDifference(baseline, changed);
if (difference.MeanAbsoluteRgbDelta < 1 || difference.ChangedPixelCount < 128)
{
    throw new InvalidOperationException(
        $"Standard acceptance rejected: directional-light edit was not visible " +
        $"(mean RGB delta {difference.MeanAbsoluteRgbDelta:F4}, changed pixels {difference.ChangedPixelCount}).");
}

device.WaitIdle();
StandardScene.ResetFrameSubmissionSamples();
for (int i = 0; i < StandardScene.FrameSamples; i++)
{
    long started = Stopwatch.GetTimestamp();
    host.Tick(1d / 60);
    StandardScene.RecordFrameSubmission(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
}
device.WaitIdle();
using JsonDocument timing = JsonDocument.Parse(StandardScene.GetFrameSubmissionJson());
JsonElement timingMetrics = timing.RootElement;
if (timingMetrics.GetProperty("frameCount").GetInt32() != StandardScene.FrameSamples)
{
    throw new InvalidOperationException("Standard acceptance rejected: frame timing sample count is incomplete.");
}

#if REPLAY_D3D12
string runner = "windows-d3d12";
#else
string runner = OperatingSystem.IsWindows() ? "windows-vulkan" : "linux-vulkan";
#endif
string resultPath = Environment.GetEnvironmentVariable("AIBOU_REPLAY_RESULT")
    ?? Path.Combine(AppContext.BaseDirectory, "r12-standard.json");
using var reportBuffer = new MemoryStream();
using (var writer = new Utf8JsonWriter(reportBuffer, new JsonWriterOptions { Indented = true }))
{
    writer.WriteStartObject();
    writer.WriteNumber("formatVersion", 1);
    writer.WriteString("id", "r12-standard");
    writer.WriteString("runner", runner);
    writer.WriteString("backend", device.BackendName);
    writer.WriteString("adapter", device.Capabilities.AdapterName);
    writer.WriteNumber("pipelineCount", renderer.ShaderLibrary!.Pipelines.CreatedCount);
    writer.WriteString("status", "passed");
    writer.WriteStartObject("metrics");
    writer.WriteNumber("archiveBytes", archiveBytes.LongLength);
    writer.WriteNumber("variantCount", archive.VariantIdentities.Count);
    writer.WritePropertyName("frameTiming");
    timingMetrics.WriteTo(writer);
    writer.WriteStartObject("imageDifference");
    writer.WriteNumber("meanAbsoluteRgbDelta", difference.MeanAbsoluteRgbDelta);
    writer.WriteNumber("changedPixelCount", difference.ChangedPixelCount);
    writer.WriteNumber("maxChannelDelta", difference.MaxChannelDelta);
    writer.WriteEndObject();
    writer.WriteEndObject();
    writer.WriteStartObject("details");
    writer.WritePropertyName("profile");
    writer.WriteRawValue(profileJson);
    writer.WriteStartObject("image");
    writer.WriteNumber("width", width);
    writer.WriteNumber("height", height);
    writer.WriteString("format", "RGBA8 back-buffer readback");
    writer.WriteEndObject();
    writer.WriteEndObject();
    writer.WriteEndObject();
}
await File.WriteAllBytesAsync(resultPath, reportBuffer.ToArray());
Console.WriteLine(
    $"R12 Standard package replay passed: {device.BackendName}; " +
    $"{difference.ChangedPixelCount} changed pixels; mean submit {timingMetrics.GetProperty("mean").GetDouble():F4} ms.");

static byte[] ReadFrame(IRhiDevice device)
{
    var pixels = new byte[StandardScene.Width * StandardScene.Height * 4];
    if (!device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out uint width, out uint height) ||
        width != StandardScene.Width ||
        height != StandardScene.Height)
    {
        throw new InvalidOperationException(
            $"Standard acceptance rejected: {device.BackendName} does not provide the required RGBA8 back-buffer readback.");
    }
    return pixels;
}

static (double MeanAbsoluteRgbDelta, int ChangedPixelCount, int MaxChannelDelta) MeasureDifference(
    ReadOnlySpan<byte> before,
    ReadOnlySpan<byte> after)
{
    long total = 0;
    int changedPixels = 0;
    int maxChannelDelta = 0;
    for (int pixel = 0; pixel < before.Length; pixel += 4)
    {
        int pixelDelta = 0;
        for (int channel = 0; channel < 3; channel++)
        {
            int delta = Math.Abs(before[pixel + channel] - after[pixel + channel]);
            total += delta;
            pixelDelta += delta;
            maxChannelDelta = Math.Max(maxChannelDelta, delta);
        }
        if (pixelDelta >= 12)
        {
            changedPixels++;
        }
    }
    return (total / (double)(before.Length / 4 * 3), changedPixels, maxChannelDelta);
}
