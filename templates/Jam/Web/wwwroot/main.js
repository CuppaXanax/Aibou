const canvas = document.getElementById('game');
const status = document.getElementById('status');
const pointers = new Set();
let space = false;
let failed = false;

function fail(error) {
    if (failed) return;
    failed = true;
    console.error(error);
    status.textContent = error.message || String(error);
}

canvas.addEventListener('pointerdown', event => {
    canvas.focus();
    canvas.setPointerCapture(event.pointerId);
    pointers.add(event.pointerId);
});
for (const name of ['pointerup', 'pointercancel', 'lostpointercapture']) {
    canvas.addEventListener(name, event => pointers.delete(event.pointerId));
}
window.addEventListener('keydown', event => {
    if (event.code !== 'Space') return;
    event.preventDefault();
    space = true;
});
window.addEventListener('keyup', event => {
    if (event.code === 'Space') space = false;
});
window.addEventListener('blur', () => {
    pointers.clear();
    space = false;
});

function fitCanvas() {
    const scale = Math.min(window.devicePixelRatio || 1, 2);
    const width = Math.max(1, Math.round(canvas.clientWidth * scale));
    const height = Math.max(1, Math.round(canvas.clientHeight * scale));
    if (canvas.width !== width) canvas.width = width;
    if (canvas.height !== height) canvas.height = height;
}

async function loadPak() {
    const response = await fetch('./Content/content.pak');
    if (response.status === 404) return null;
    if (!response.ok) throw new Error(`Content/content.pak: HTTP ${response.status}`);
    return new Uint8Array(await response.arrayBuffer());
}

async function boot() {
    performance.mark('aibou.boot');
    if (!window.isSecureContext || !navigator.gpu)
        throw new Error('Open this game in a WebGPU browser over HTTPS or localhost.');

    const [{ dotnet }, gpu, audio, { state }] = await Promise.all([
        import('./_framework/dotnet.js'), import('./aibou-webgpu.js'),
        import('./aibou-audio.js'), import('./state.js')
    ]);
    fitCanvas();
    await gpu.initWebGpu(canvas);
    performance.mark('aibou.gpu');
    state.gpuDevice.addEventListener('uncapturederror', event => fail(event.error));
    state.gpuDevice.lost.then(info => fail(new Error(`WebGPU device lost. Reload the game. ${info.message}`)));
    audio.initAudio(); // Installs the engine's gesture handlers for suspended audio contexts.
    const [runtime, pak] = await Promise.all([dotnet.create(), loadPak()]);
    performance.mark('aibou.runtime');
    runtime.setModuleImports('aibouWebGpu', gpu);
    runtime.setModuleImports('aibouAudio', audio);
    const { Jam } = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    const capture = globalThis.aibouCapture === true;
    let archive = null;
    if (Jam.Program.RequiresArchive() && !capture) {
        const response = await fetch('./shaders.bin');
        if (!response.ok) throw new Error(`shaders.bin: HTTP ${response.status}`);
        archive = new Uint8Array(await response.arrayBuffer());
    }
    performance.mark('aibou.assets');
    await gpu.warmupPipelines(() => Jam.Program.Initialize(canvas.width, canvas.height, pak, archive, capture));
    performance.mark('aibou.initialized');
    if (capture) globalThis.exportShaders = () => Array.from(Jam.Program.ExportShaders());
    if (failed) return;

    let start, last;
    let firstInput = true;
    function frame(now) {
        if (failed) return;
        try {
            start ??= now;
            const delta = last === undefined ? 1 / 60 : Math.min((now - last) / 1000, 0.1);
            last = now;
            fitCanvas();
            const pressed = space || pointers.size > 0;
            Jam.Program.Frame((now - start) / 1000, delta, pressed, canvas.width, canvas.height);
            if (firstInput && pressed) {
                performance.mark('aibou.input-frame');
                firstInput = false;
            }
            if (now === start && !failed) {
                performance.mark('aibou.first-frame');
                status.textContent = '';
            }
            requestAnimationFrame(frame);
        } catch (error) {
            fail(error);
        }
    }
    requestAnimationFrame(frame);
}

boot().catch(fail);
