const canvas = document.getElementById('game');
const splash = document.getElementById('boot-splash');
const bootTitle = document.getElementById('boot-title');
const bootMessage = document.getElementById('boot-message');
const bootDetail = document.getElementById('boot-detail');
const bootProgress = document.getElementById('boot-progress');
const progressBar = document.querySelector('[role="progressbar"]');
const bootError = document.getElementById('boot-error');
const pointers = new Map();
const keys = new Set();
const controls = ['Space', 'KeyA', 'KeyD', 'ArrowLeft', 'ArrowRight'];
let failed = false;
let progress = 4;
const progressTimers = new Set();
function setProgress(value, detail) {
    progress = Math.max(progress, Math.min(value, 96));
    bootProgress.style.width = `${progress}%`;
    progressBar.setAttribute('aria-valuenow', String(Math.round(progress)));
    bootDetail.textContent = detail;
}
function startProgress(message, detail, ceiling) {
    bootMessage.textContent = message;
    bootDetail.textContent = detail;
    const timer = setInterval(() => setProgress(progress + 1.2, detail), 320);
    progressTimers.add(timer);
    return () => {
        clearInterval(timer);
        progressTimers.delete(timer);
        setProgress(ceiling, detail);
    };
}
function hideSplash() {
    if (splash.classList.contains('is-leaving')) return;
    splash.classList.remove('is-loading');
    splash.classList.add('is-leaving');
    setTimeout(() => splash.remove(), 520);
}
function registerServiceWorker() {
    if ('serviceWorker' in navigator) {
        navigator.serviceWorker.register('./service-worker.js').catch(error => console.warn('Offline startup is unavailable.', error));
    }
}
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
    for (const timer of progressTimers) clearInterval(timer);
    progressTimers.clear();
    console.error(error);
    splash.classList.remove('is-loading');
    splash.classList.add('is-failed');
    const webGpuUnavailable = !window.isSecureContext || !navigator.gpu;
    bootTitle.textContent = webGpuUnavailable ? 'WebGPU is required' : 'Unable to start the game';
    bootMessage.textContent = webGpuUnavailable
        ? 'This Aibou game needs a browser with WebGPU enabled.'
        : 'The game could not finish loading.';
    bootDetail.textContent = webGpuUnavailable
        ? 'Use a current WebGPU-capable browser over HTTPS or localhost.'
        : 'Reload the page to try again.';
    bootError.textContent = webGpuUnavailable ? '' : (error.message || String(error));
}
registerServiceWorker();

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
        throw new Error('WebGPU is unavailable.');

    setProgress(12, 'Loading WebGPU and .NET startup modules');
    const [{ dotnet }, gpu, audio, { state }] = await Promise.all([
        import('./_framework/dotnet.js'),
        import('./_content/Aibou.RHI.WebGpu/aibou-webgpu.js'),
        import('./_content/Aibou.Audio.WebAudio/aibou-audio.js'),
        import('./_content/Aibou.RHI.WebGpu/state.js')
    ]);
    fitCanvas();
    setProgress(24, 'Requesting a WebGPU device');
    await gpu.initWebGpu(canvas);
    performance.mark('aibou.gpu');
    state.gpuDevice.addEventListener('uncapturederror', event => fail(event.error));
    state.gpuDevice.lost.then(info => fail(new Error(`WebGPU device lost. Reload the game. ${info.message}`)));
    audio.initAudio(); // Installs the engine's gesture handlers for suspended audio contexts.
    const runtimeBuilder = window.crossOriginIsolated
        ? dotnet.withConfig({ pthreadPoolInitialSize: Math.max(1, Math.min(navigator.hardwareConcurrency || 4, 12)) })
        : dotnet;
    const finishRuntimeProgress = startProgress('Starting the Aibou runtime…', 'Downloading and initializing .NET WebAssembly', 50);
    const runtime = await runtimeBuilder.create();
    finishRuntimeProgress();
    performance.mark('aibou.runtime');
    runtime.setModuleImports('aibouWebGpu', gpu);
    runtime.setModuleImports('aibouAudio', audio);
    const platform = await import('./_content/Aibou.Platform.Web/aibou-platform.js');
    runtime.setModuleImports('aibouPlatform', platform);
    const { JamStarter } = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    if (new URLSearchParams(location.search).has('aibou-thread-smoke')) {
        const threadProbe = await JamStarter.Program.WorkerThreadProbe();
        const [mainThreadId, workerThreadId] = threadProbe.split(':').map(Number);
        document.documentElement.dataset.aibouThreadSmokeProbe = threadProbe;
        document.documentElement.dataset.aibouThreadSmokePassed = String(mainThreadId !== workerThreadId);
        if (document.documentElement.dataset.aibouThreadSmokePassed !== 'true')
            throw new Error(`Task.Run did not execute on a separate managed worker thread (${threadProbe}).`);
    }
    const packaged = await JamStarter.Program.IsPackaged();
    const materialPath = './Content/Player.aiboumat';
    const finishAssetProgress = startProgress('Loading game assets…', 'Preparing content and materials', 80);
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
    await JamStarter.Program.PrepareContent(manifest);
    setProgress(88, 'Preparing WebGPU rendering pipelines');
    await gpu.warmupPipelines(() => JamStarter.Program.Initialize(canvas.width, canvas.height));
    await JamStarter.Program.LoadContent(looseMaterial);
    finishAssetProgress();
    if (JamStarter.Program.ReloadMaterial) {
        window.addEventListener('focus', async () => {
            try {
                await JamStarter.Program.ReloadMaterial(await loadBytes(materialPath, 'no-store'));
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
            await JamStarter.Program.Frame(delta, move, pressed, canvas.width, canvas.height);
            if (firstInput && pressed) {
                performance.mark('aibou.input-frame');
                firstInput = false;
            }
            if (now === start && !failed) {
                performance.mark('aibou.first-frame');
                bootMessage.textContent = 'Ready';
                bootProgress.style.width = '100%';
                progressBar.setAttribute('aria-valuenow', '100');
                hideSplash();
            }
            requestAnimationFrame(frame);
        } catch (error) {
            fail(error);
        }
    }
    requestAnimationFrame(frame);
}

boot().catch(fail);
