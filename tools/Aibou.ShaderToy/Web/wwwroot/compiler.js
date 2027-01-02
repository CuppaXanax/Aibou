import { dotnet } from './_framework/dotnet.js';

// A second runtime owns Roslyn. Do not run Main here: Avalonia and WebGPU stay on the UI thread.
performance.setResourceTimingBufferSize(1000);
const runtime = dotnet.create().then(async host => {
    const exports = await host.getAssemblyExports(host.getConfig().mainAssemblyName);
    return exports.BrowserCompiler;
});
let reportDownloads = true;
self.onmessage = async event => {
    try {
        const compiler = await runtime;
        const start = performance.now();
        const result = compiler.Translate(event.data);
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
};
