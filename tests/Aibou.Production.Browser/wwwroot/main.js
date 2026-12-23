import { dotnet } from './_framework/dotnet.js';
import * as aibouWebGpu from './_content/Aibou.Rhi.WebGpu/aibou-webgpu.js';

const status = document.querySelector('#status');
try {
    const gpuCanvas = document.querySelector('#aibou-gpu-canvas');
    const hasWebGpu = !!navigator.gpu;
    if (hasWebGpu) await aibouWebGpu.initWebGpu(gpuCanvas);
    const runtime = await dotnet.create();
    const { ProductionProbe } = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    runtime.setModuleImports('aibouWebGpu', aibouWebGpu);
    await ProductionProbe.CheckCapabilities();
    if (hasWebGpu) await ProductionProbe.CheckWebGpuShaderContracts();
    if (new URLSearchParams(location.search).has('webrtc')) {
        await ProductionProbe.CheckWebRtc();
    }
    const context = document.querySelector('canvas').getContext('2d');
    const draw = offset => {
        const pixels = Uint8ClampedArray.from(atob(ProductionProbe.Raster(offset)), c => c.charCodeAt(0));
        context.putImageData(new ImageData(pixels, 96, 64), 0, 0);
        return context.getImageData(0, 0, 96, 64).data;
    };
    const start = draw(0);
    const end = draw(12);
    const drawStart = draw(0);
    if (!start.some((value, i) => i % 4 !== 3 && value !== end[i]) ||
        !start.every((value, i) => value === drawStart[i])) throw new Error('Vector playback failed.');
    status.textContent = '';
} catch (error) {
    status.textContent = String(error);
}
