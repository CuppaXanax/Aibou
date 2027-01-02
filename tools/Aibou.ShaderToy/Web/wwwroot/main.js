import * as gpu from './_content/Aibou.RHI.WebGpu/aibou-webgpu.js';
import { state } from './_content/Aibou.RHI.WebGpu/state.js';

const canvas = document.getElementById('aibou-canvas');
performance.setResourceTimingBufferSize(1000);
canvas.width = Math.max(1, Math.round(canvas.clientWidth * devicePixelRatio));
canvas.height = Math.max(1, Math.round(canvas.clientHeight * devicePixelRatio));
const query = new URLSearchParams(location.search);
const preview = !query.has('quarantined') && (!query.has('showcase') || query.get('showcase') === 'Aurora');
const startup = preview ? fetch('./Aurora.json').then(response => response.json()) : null;
await gpu.initWebGpu(canvas);
let stopPreview;
if (startup) {
    try {
        stopPreview = await showAurora(await startup);
    } catch (error) {
        console.warn('Startup preview unavailable', error);
    }
}
state.gpuDevice.lost.then(info => {
    if (info.reason !== 'destroyed') {
        console.warn('WebGPU lost; recreating the browser runtime', info.message);
        const safe = new URL(location.href);
        safe.searchParams.set('quarantined', '1');
        location.replace(safe.href);
    }
});
const startWorker = () => new Worker(new URL('./compiler.js', import.meta.url), { type: 'module' });
const { dotnet } = await import('./_framework/dotnet.js');
const runtime = await dotnet.create();
let worker = startWorker();
runtime.setModuleImports('shaderToy', {
    validate: gpu.warmupPipelines,
    verify: () => new URLSearchParams(location.search).has('verify-live'),
    quarantined() {
        const url = new URL(location.href);
        if (!url.searchParams.has('quarantined')) return false;
        url.searchParams.delete('quarantined');
        history.replaceState(null, '', url);
        return true;
    },
    options() {
        const query = new URLSearchParams(location.search);
        const args = ['theme', 'showcase', 'time', 'frames'].filter(key => query.has(key)).map(key => `--${key}=${query.get(key)}`);
        if (query.has('capture')) args.push('--capture');
        if (query.has('gallery')) args.push('--gallery');
        return args;
    },
    restore() {
        if (new URLSearchParams(location.search).has('verify-live')) return null;
        try { return sessionStorage.getItem('shaderToy.document'); }
        catch { return null; }
    },
    store(text) {
        if (new URLSearchParams(location.search).has('verify-live')) return;
        try { sessionStorage.setItem('shaderToy.document', text); }
        catch (error) { console.warn('Session autosave unavailable', error); }
    },
    fullscreen() {
        if (document.fullscreenElement) document.exitFullscreen();
        else document.documentElement.requestFullscreen();
    },
    async readRed(handle) {
        const texture = state.textures.get(handle);
        const buffer = state.gpuDevice.createBuffer({
            size: 4, usage: GPUBufferUsage.COPY_DST | GPUBufferUsage.MAP_READ
        });
        try {
            const encoder = state.gpuDevice.createCommandEncoder();
            const origin = [Math.floor(texture.width / 2), Math.floor(texture.height / 2)];
            encoder.copyTextureToBuffer({ texture, origin }, { buffer }, [1, 1]);
            state.gpuDevice.queue.submit([encoder.finish()]);
            await buffer.mapAsync(GPUMapMode.READ);
            return new Uint8Array(buffer.getMappedRange())[0];
        } finally {
            buffer.destroy();
        }
    },
    async capture(handle) {
        const texture = state.textures.get(handle);
        if (!texture) throw new Error('No viewport texture');
        const { width, height } = texture;
        const bytesPerRow = Math.ceil(width / 64) * 256;
        const buffer = state.gpuDevice.createBuffer({
            size: height * bytesPerRow, usage: GPUBufferUsage.COPY_DST | GPUBufferUsage.MAP_READ
        });
        try {
            const encoder = state.gpuDevice.createCommandEncoder();
            encoder.copyTextureToBuffer({ texture }, { buffer, bytesPerRow }, [width, height]);
            state.gpuDevice.queue.submit([encoder.finish()]);
            await buffer.mapAsync(GPUMapMode.READ);
            const rgba = new Uint8Array(buffer.getMappedRange());
            const image = new ImageData(width, height);
            for (let i = 0; i < height; i++) {
                const offset = i * bytesPerRow;
                image.data.set(rgba.subarray(offset, offset + width * 4), i * width * 4);
            }
            const output = new OffscreenCanvas(width, height);
            output.getContext('2d').putImageData(image, 0, 0);
            const link = document.createElement('a');
            link.href = URL.createObjectURL(await output.convertToBlob({ type: 'image/png' }));
            link.download = 'shader.png';
            link.click();
            setTimeout(() => URL.revokeObjectURL(link.href), 1000);
        } finally {
            buffer.destroy();
        }
    },
    // The managed queue admits only one in-flight translation.
    cancelDebounce() {
        worker?.postMessage(null);
    },
    compile(text) {
        return new Promise((resolve, reject) => {
            worker ??= startWorker();
            worker.onerror = event => {
                worker.terminate();
                worker = undefined;
                reject(new Error(event.message));
            };
            worker.onmessage = ({ data }) => {
                if (data.error) {
                    reject(new Error(data.error));
                } else {
                    if (data.downloads) {
                        const page = performance.getEntriesByType('resource')
                            .filter(resource => resource.name.includes('/Microsoft.CodeAnalysis.'))
                            .map(({ name, transferSize, encodedBodySize, decodedBodySize }) =>
                                ({ name, transferSize, encodedBodySize, decodedBodySize }));
                        console.info('Roslyn resources', JSON.stringify({ page, worker: data.downloads }));
                    }
                    if (!data.cancelled) console.info(`Roslyn worker: ${data.milliseconds.toFixed(2)} ms`);
                    resolve(data.result);
                }
            };
            worker.postMessage(text);
        });
    }
});
runtime.setModuleImports('aibouWebGpu', {
    ...gpu,
    // Change the backing store at the RHI frame boundary, not during an in-flight DOM resize.
    configureSurface(id, width, height) {
        stopPreview?.();
        stopPreview = undefined;
        canvas.width = width;
        canvas.height = height;
        gpu.configureSurface(id, width, height);
    }
});
console.info('WASM resources', JSON.stringify(runtime.getConfig().resources));
await runtime.runMain();

// Draw the generator's actual single-pass shader on the RHI device while the managed
// runtime and fonts load. The first managed surface configuration takes ownership.
async function showAurora(shader) {
    const { gpuDevice: device, gpuContext: context, canvasFormat: format } = state;
    function stage(entryPoint) {
        const code = shader.Entries.find(entry => entry.Name === entryPoint).Wgsl;
        return { entryPoint, module: device.createShaderModule({ code }) };
    }
    const pipeline = await device.createRenderPipelineAsync({
        layout: 'auto', vertex: stage('MainVS'), fragment: { ...stage('ImagePS'), targets: [{ format }] }
    });
    const data = new Float32Array(20 + shader.Parameters.length * 4);
    const { width, height } = canvas;
    data.set([width, height]);
    data.set([1 / width, 1 / height, width / height, 1], 16);
    for (const parameter of shader.Parameters) data.set(parameter.Initial, parameter.ByteOffset / 4);
    const buffer = device.createBuffer({ size: data.byteLength, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
    const group = device.createBindGroup({
        layout: pipeline.getBindGroupLayout(0), entries: [{ binding: 0, resource: { buffer } }]
    });
    let next;
    function draw(now) {
        data[2] = query.has('time') ? Number(query.get('time')) : now / 1000;
        device.queue.writeBuffer(buffer, 0, data);
        const encoder = device.createCommandEncoder();
        const pass = encoder.beginRenderPass({ colorAttachments: [{
            view: context.getCurrentTexture().createView(), loadOp: 'clear', storeOp: 'store'
        }] });
        pass.setPipeline(pipeline);
        pass.setBindGroup(0, group);
        pass.draw(3);
        pass.end();
        device.queue.submit([encoder.finish()]);
        next = requestAnimationFrame(draw);
    }
    draw(performance.now());
    await device.queue.onSubmittedWorkDone();
    await new Promise(requestAnimationFrame);
    console.info(`First Aurora GPU frame: ${performance.now().toFixed(1)} ms`);
    return () => {
        cancelAnimationFrame(next);
        buffer.destroy();
    };
}
