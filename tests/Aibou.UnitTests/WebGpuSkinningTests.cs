using System.Runtime.InteropServices;
using System.Text.Json;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Tool;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WebGpuSkinningTests
{
    [Fact]
    [Trait(TestCategory.Name, TestCategory.Gpu)]
    public async Task GeneratedVertexFactoryReadsNinthInfluenceFromBothPalettes()
    {
        if (Environment.GetEnvironmentVariable("AIBOU_TEST_WEBGPU") != "1")
        {
            return;
        }

        var surface = BuiltInShaderGraphs.Unlit();
        var sources = new InMemoryShaderSourceProvider();
        string path = new ShaderPassSource { LogicalPath = ShaderLibrary.GetGeneratedSurfacePath(surface.Name) }
            .ResolvePath(RhiShaderTarget.Wgsl);
        sources.SetSource(path, ShaderGraphTestEmitters.Compile(surface).Wgsl);
        var pp = new ShaderPreprocessor(new CompositeShaderSourceProvider(sources, new Aibou.Shaders.Generated.GeneratedShaderSourceProvider()));
        string shader = pp.Preprocess("Wgsl/Passes/ForwardMain.wgsl", new HashSet<string> { "AIBOU_BACKEND_WGSL", "AIBOU_SKINNED" },
            new Dictionary<string, string>
            {
                ["AibouSurface"] = path,
                ["AibouSurfaceModule"] = string.Empty
            }, emitLineDirectives: false);
        shader += """

            struct ProbeResult { @builtin(position) position: vec4f, @location(0) weights: vec2f }
            @vertex fn probeVS() -> ProbeResult {
                let b = vec4u(0, 1, 2, 3);
                let w = vec4f(0.1);
                let c = ComputeSkinCurrWithExtras(b, w, 0u, 257u, 0u, true);
                let p = ComputeSkinPrevWithExtras(b, w, 0u, 257u, 0u, true);
                return ProbeResult(vec4f(0, 0, 0, 1), vec2f(c[0][0], p[0][0]));
            }
            @fragment fn probePS(input: ProbeResult) -> @location(0) vec4f {
                return vec4f(input.weights, 0, 1);
            }
            """;
        int vertexCountWord = (Marshal.SizeOf<MaterialGpuParams>() + Marshal.OffsetOf<DrawGpuParams>(nameof(DrawGpuParams.MorphVertexCount)).ToInt32()) / sizeof(uint);
        string script = $$$"""
            (async () => {
              const adapter = await navigator.gpu.requestAdapter();
              if (!adapter) return "No WebGPU adapter";
              const device = await adapter.requestDevice();
              try {
                const module = device.createShaderModule({code: "{{{JsonEncodedText.Encode(shader)}}}"});
                const errors = (await module.getCompilationInfo()).messages.filter(m => m.type === "error");
                if (errors.length) return errors.map(m => `${m.lineNum}: ${m.message}`).join("\n");
                const pipeline = await device.createRenderPipelineAsync({
                  layout: "auto", primitive: {topology: "point-list"},
                  vertex: {module, entryPoint: "probeVS"},
                  fragment: {module, entryPoint: "probePS", targets: [{format: "rgba8unorm"}]}
                });
                function entry(binding, data) {
                  const usage = binding === 0 ? GPUBufferUsage.UNIFORM : GPUBufferUsage.STORAGE;
                  const buffer = device.createBuffer({size: data.byteLength, usage: usage | GPUBufferUsage.COPY_DST});
                  device.queue.writeBuffer(buffer, 0, data);
                  return {binding, resource: {buffer}};
                }
                const draw = new Uint32Array(40);
                draw[{{{vertexCountWord}}}] = 1;
                const curr = new Float32Array(257 * 16), prev = new Float32Array(curr.length);
                curr[256 * 16] = 1;
                prev[256 * 16] = 2;
                const stream = new Uint32Array([0,5, 4,0, 5,0, 6,0, 7,0, 256,0]);
                const floats = new Float32Array(stream.buffer);
                for (let i = 3; i < 11; i += 2) floats[i] = 0.1;
                floats[11] = 0.2;
                const group = device.createBindGroup({layout: pipeline.getBindGroupLayout(0),
                  entries: [entry(0,draw), entry(2,curr), entry(3,prev), entry(8,stream)]});
                const texture = device.createTexture({size:[1,1], format:"rgba8unorm",
                  usage:GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.COPY_SRC});
                const out = device.createBuffer({size:4, usage:GPUBufferUsage.COPY_DST | GPUBufferUsage.MAP_READ});
                const encoder = device.createCommandEncoder();
                const pass = encoder.beginRenderPass({colorAttachments:[{
                  view:texture.createView(), loadOp:"clear", storeOp:"store", clearValue:[0,0,0,0]
                }]});
                pass.setPipeline(pipeline);
                pass.setBindGroup(0, group);
                pass.draw(1);
                pass.end();
                encoder.copyTextureToBuffer({texture}, {buffer:out}, [1,1]);
                device.queue.submit([encoder.finish()]);
                await out.mapAsync(GPUMapMode.READ);
                return Array.from(new Uint8Array(out.getMappedRange())).join(",");
              } finally { device.destroy(); }
            })().catch(e => String(e))
            """;
        string page = Path.Combine(Path.GetTempPath(), $"aibou-skin-{Guid.NewGuid():N}.html");
        try
        {
            await File.WriteAllTextAsync(page, "<!doctype html><title>Skinning</title>");
            await using var browser = await CdpBrowser.LaunchAsync();
            var session = browser.Session;
            string url = new Uri(page).AbsoluteUri;
            await session.SendAsync("Page.navigate", new CdpNavigateParameters(url), CdpJsonContext.Default.CdpNavigateParameters);
            var tree = await BrowserSmokeCommand.WaitForFrameAsync(session, f => f.Url == url);
            int context = await BrowserSmokeCommand.CreateContextAsync(session, tree.FrameTree.Frame.Id, "Skinning");
            var pixel = await BrowserSmokeCommand.EvaluateAsync(session, context, script);
            Assert.Equal("51,102,0,255", pixel.GetString());
        }
        finally
        {
            File.Delete(page);
        }
    }
}
