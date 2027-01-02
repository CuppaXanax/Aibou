import { dotnet } from './_framework/dotnet.js';
import * as gpu from './_content/Aibou.RHI.WebGpu/aibou-webgpu.js';

const canvas = document.getElementById('aibou-canvas');
await gpu.initWebGpu(canvas);
const runtime = await dotnet.create();
runtime.setModuleImports('aibouWebGpu', {
    ...gpu,
    // Change the backing store at the RHI frame boundary, not during an in-flight DOM resize.
    configureSurface(id, width, height) {
        canvas.width = width;
        canvas.height = height;
        gpu.configureSurface(id, width, height);
    }
});
console.info('WASM resources', JSON.stringify(runtime.getConfig().resources));
await runtime.runMain();
