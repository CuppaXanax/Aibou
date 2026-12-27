const canvas = document.getElementById('game');
const status = document.getElementById('status');
const pointers = new Map();
const keys = new Set();
const controls = ['Space', 'KeyA', 'KeyD', 'ArrowLeft', 'ArrowRight'];
let failed = false;
let readGamepads = navigator.getGamepads?.bind(navigator);
try {
    readGamepads?.();
} catch (error) {
    // A cross-origin game embed may deny gamepad access.
    if (error.name !== 'SecurityError') throw error;
    readGamepads = undefined;
}

function fail(error) {
    if (failed) return;
    failed = true;
    console.error(error);
    status.textContent = error.message || String(error);
}

canvas.addEventListener('pointerdown', event => {
    canvas.focus();
    canvas.setPointerCapture(event.pointerId);
    pointers.set(event.pointerId, event.offsetX < canvas.clientWidth / 2 ? -1 : 1);
});
for (const name of ['pointerup', 'pointercancel', 'lostpointercapture']) {
    canvas.addEventListener(name, event => pointers.delete(event.pointerId));
}
window.addEventListener('keydown', event => {
    if (!controls.includes(event.code)) return;
    event.preventDefault();
    keys.add(event.code);
});
window.addEventListener('keyup', event => {
    keys.delete(event.code);
});
window.addEventListener('blur', () => {
    pointers.clear();
    keys.clear();
});

function fitCanvas() {
    const scale = Math.min(window.devicePixelRatio || 1, 2);
    const width = Math.max(1, Math.round(canvas.clientWidth * scale));
    const height = Math.max(1, Math.round(canvas.clientHeight * scale));
    if (canvas.width !== width) canvas.width = width;
    if (canvas.height !== height) canvas.height = height;
}

async function loadBytes(path, cache = 'default') {
    const response = await fetch(path, { cache });
    if (!response.ok) throw new Error(`${path}: HTTP ${response.status}`);
    return new Uint8Array(await response.arrayBuffer());
}

async function boot() {
    performance.mark('aibou.boot');
    if (!window.isSecureContext || !navigator.gpu)
        throw new Error('Open this game in a WebGPU browser over HTTPS or localhost.');

    const [{ dotnet }, gpu, audio, { state }] = await Promise.all([
        import('./_framework/dotnet.js'),
        import('./_content/Aibou.RHI.WebGpu/aibou-webgpu.js'),
        import('./_content/Aibou.Audio.WebAudio/aibou-audio.js'),
        import('./_content/Aibou.RHI.WebGpu/state.js')
    ]);
    fitCanvas();
    await gpu.initWebGpu(canvas);
    performance.mark('aibou.gpu');
    state.gpuDevice.addEventListener('uncapturederror', event => fail(event.error));
    state.gpuDevice.lost.then(info => fail(new Error(`WebGPU device lost. Reload the game. ${info.message}`)));
    audio.initAudio(); // Installs the engine's gesture handlers for suspended audio contexts.
    const runtimeBuilder = window.crossOriginIsolated
        ? dotnet.withConfig({ pthreadPoolInitialSize: Math.max(1, Math.min(navigator.hardwareConcurrency || 4, 12)) })
        : dotnet;
    const runtime = await runtimeBuilder.create();
    performance.mark('aibou.runtime');
    runtime.setModuleImports('aibouWebGpu', gpu);
    runtime.setModuleImports('aibouAudio', audio);
    const platform = await import('./_content/Aibou.Platform.Web/aibou-platform.js');
    runtime.setModuleImports('aibouPlatform', platform);
    const { Jam } = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    if (new URLSearchParams(location.search).has('aibou-thread-smoke')) {
        const threadProbe = await Jam.Program.WorkerThreadProbe();
        const [mainThreadId, workerThreadId] = threadProbe.split(':').map(Number);
        document.documentElement.dataset.aibouThreadSmokeProbe = threadProbe;
        document.documentElement.dataset.aibouThreadSmokePassed = String(mainThreadId !== workerThreadId);
        if (document.documentElement.dataset.aibouThreadSmokePassed !== 'true')
            throw new Error(`Task.Run did not execute on a separate managed worker thread (${threadProbe}).`);
    }
    const packaged = await Jam.Program.IsPackaged();
    const materialPath = './Content/Player.aiboumat';
    const [manifest, looseMaterial] = await Promise.all([
        packaged ? loadBytes('./Content/manifest.json', 'no-cache') : null,
        packaged ? null : loadBytes(materialPath, 'no-store')
    ]);
    if (manifest) {
        const contentManifest = JSON.parse(new TextDecoder().decode(manifest));
        const bundles = contentManifest.packages.map(packageInfo =>
            new URL(`./Content/${packageInfo.fileName}`, document.baseURI).href);
        await platform.pruneContentCache(bundles);
    }
    performance.mark('aibou.assets');
    await Jam.Program.PrepareContent(manifest);
    await gpu.warmupPipelines(() => Jam.Program.Initialize(canvas.width, canvas.height));
    await Jam.Program.LoadContent(looseMaterial);
    if (Jam.Program.ReloadMaterial) {
        window.addEventListener('focus', async () => {
            try {
                await Jam.Program.ReloadMaterial(await loadBytes(materialPath, 'no-store'));
            } catch (error) {
                console.warn('Keeping the last good material.', error);
            }
        });
    }
    performance.mark('aibou.initialized');
    if (failed) return;

    let start, last;
    let firstInput = true;
    async function frame(now) {
        if (failed) return;
        try {
            start ??= now;
            const delta = last === undefined ? 1 / 60 : Math.min((now - last) / 1000, 0.1);
            last = now;
            fitCanvas();
            const pad = readGamepads?.()[0];
            const axis = pad?.axes[0] ?? 0;
            const move = pointers.values().next().value ??
                (Number(keys.has('KeyD') || keys.has('ArrowRight')) -
                 Number(keys.has('KeyA') || keys.has('ArrowLeft')) +
                 (Math.abs(axis) > 0.15 ? axis : 0));
            const pressed = keys.has('Space') || pointers.size > 0 || !!pad?.buttons[0]?.pressed;
            await Jam.Program.Frame(delta, move, pressed, canvas.width, canvas.height);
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
