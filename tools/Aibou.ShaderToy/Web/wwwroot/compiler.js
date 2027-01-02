import { dotnet } from './_framework/dotnet.js';

// A second runtime owns Roslyn. Do not run Main here: Avalonia and WebGPU stay on the UI thread.
performance.setResourceTimingBufferSize(1000);
const runtime = dotnet.create().then(async host => {
    const exports = await host.getAssemblyExports(host.getConfig().mainAssemblyName);
    const compiler = exports.BrowserCompiler;
    compiler.Translate(`[Slider(0f, 1f, 0.9f)] public float Decay;
        static Float4 BufferA(Float2 uv) { return A.SampleLevel(Linear, uv, 0f) * U.Decay; }
        static Float4 Image(Float2 uv) { return new Float4(uv, 0f, 1f) + A.SampleLevel(Linear, uv, 0f); }`);
    return compiler;
});
let reportDownloads = true;
let timer;
self.onmessage = ({ data }) => {
    if (data === null) {
        if (timer !== undefined) {
            clearTimeout(timer);
            timer = undefined;
            self.postMessage({ result: '', cancelled: true });
        }
        return;
    }
    timer = setTimeout(translate, 90, data);
};
async function translate(text) {
    timer = undefined;
    try {
        const compiler = await runtime;
        const start = performance.now();
        const result = compiler.Translate(text);
        const milliseconds = performance.now() - start;
        const downloads = reportDownloads ? performance.getEntriesByType('resource')
            .filter(resource => resource.name.includes('/Microsoft.CodeAnalysis.'))
            .map(({ name, transferSize, encodedBodySize, decodedBodySize }) =>
                ({ name, transferSize, encodedBodySize, decodedBodySize })) : null;
        reportDownloads = false;
        self.postMessage({ result, milliseconds, downloads });
    } catch (error) {
        self.postMessage({ error: String(error) });
    }
}
