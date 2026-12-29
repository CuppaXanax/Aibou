const canvas = document.getElementById('aibou-canvas');
const status = document.getElementById('status');
const splash = document.getElementById('boot-splash');
const bootTitle = document.getElementById('boot-title');
const bootMessage = document.getElementById('boot-message');
const bootDetail = document.getElementById('boot-detail');
const bootProgress = document.getElementById('boot-progress');
const progressBar = document.querySelector('[role="progressbar"]');
const bootError = document.getElementById('boot-error');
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
const isFileDrag = event => Array.from(event.dataTransfer?.types ?? []).includes('Files');
const dragFiles = event => {
    const files = Array.from(event.dataTransfer?.files ?? []);
    return files.length > 0 ? files : Array.from(event.dataTransfer?.items ?? [])
        .filter(item => item.kind === 'file')
        .map(item => item.getAsFile())
        .filter(file => file !== null);
};
const isValidRomDrag = event => dragFiles(event)
    .some(file => /\.(gb|gbc)$/i.test(file.name) && file.size <= 8 * 1024 * 1024);

document.addEventListener('dragover', event => {
    if (isFileDrag(event)) event.preventDefault();
});
document.addEventListener('drop', event => {
    if (isFileDrag(event)) event.preventDefault();
});
canvas.addEventListener('dragenter', event => {
    canvas.classList.toggle('drop-hover', isValidRomDrag(event));
});
canvas.addEventListener('dragover', event => {
    canvas.classList.toggle('drop-hover', isValidRomDrag(event));
});
canvas.addEventListener('dragleave', () => canvas.classList.remove('drop-hover'));
canvas.addEventListener('drop', event => {
    canvas.classList.remove('drop-hover');
    const invalid = dragFiles(event).find(file => !/\.(gb|gbc)$/i.test(file.name) || file.size > 8 * 1024 * 1024);
    if (invalid) status.textContent = fileTooLarge(invalid) ? 'ROM rejected: files must be 8 MiB or smaller.' : 'Drop rejected: choose a .gb or .gbc ROM.';
});
const fileTooLarge = file => file.size > 8 * 1024 * 1024;

let aibouWebGpu = null;

function resize() {
    const ratio = Math.min(window.devicePixelRatio || 1, 2);
    const width = Math.max(320, Math.floor(window.innerWidth * ratio));
    const height = Math.max(240, Math.floor(window.innerHeight * ratio));
    if (canvas.width !== width || canvas.height !== height) {
        canvas.width = width;
        canvas.height = height;
        aibouWebGpu?.resizeWebGpu(width, height);
    }
}

async function boot() {
    try {
        registerServiceWorker();
        if (!window.isSecureContext || !navigator.gpu) throw new Error('WebGPU is unavailable.');
        setProgress(12, 'Loading WebGPU and .NET startup modules');
        const [{ dotnet }, webGpuModule] = await Promise.all([
            import('./_framework/dotnet.js'),
            import('./_content/Aibou.RHI.WebGpu/aibou-webgpu.js')
        ]);
        aibouWebGpu = webGpuModule;
        resize();
        window.addEventListener('resize', resize);
        setProgress(24, 'Requesting a WebGPU device');
        await aibouWebGpu.initWebGpu(canvas);
        const finishRuntimeProgress = startProgress('Starting your workspace…', 'Downloading and initializing .NET WebAssembly', 54);
        const runtime = await dotnet.create();
        finishRuntimeProgress();
        runtime.setModuleImports('aibouWebGpu', aibouWebGpu);
        const config = runtime.getConfig();
        const exports = await runtime.getAssemblyExports(config.mainAssemblyName);
        const app = exports.PocketDesk.Web.WebPocketDeskApp;
        await app.Initialize(canvas.width, canvas.height);
        window.addEventListener('pagehide', () => app.Shutdown(), { once: true });

        const cartUris = ['./Cartridges/MoonHaul.gb', './Cartridges/TideRun.gbc'];
        const extra = new URLSearchParams(location.search).get('cart');
        if (extra) cartUris.push(extra);
        const finishAssetProgress = startProgress('Loading your workspace…', 'Preparing cartridges and scenes', 88);
        for (let index = 0; index < cartUris.length; index++) {
            const path = cartUris[index];
            setProgress(58 + (index / cartUris.length) * 26, `Loading cartridge ${index + 1} of ${cartUris.length}`);
            const response = await fetch(path);
            if (!response.ok) throw new Error(`Cannot load cartridge ${path}: HTTP ${response.status}`);
            await app.RegisterCartridge(path, new Uint8Array(await response.arrayBuffer()));
        }
        finishAssetProgress();

        aibouWebGpu.setDeferredPresent(true);
        status.textContent = 'PocketDesk — press 1/2/3 or E to load cartridges; right-click drag to orbit';
        let previous = performance.now();
        let stepping = false;
        function frame(now) {
            const dt = Math.min((now - previous) / 1000, .05);
            previous = now;
            resize();
            aibouWebGpu.presentLatestFrame();
            if (!splash.classList.contains('is-leaving')) {
                bootProgress.style.width = '100%';
                progressBar.setAttribute('aria-valuenow', '100');
                hideSplash();
            }
            if (!stepping) {
                stepping = true;
                app.StepFrame(dt, canvas.width, canvas.height).finally(() => { stepping = false; });
            }
            requestAnimationFrame(frame);
        }
        requestAnimationFrame(frame);
    } catch (error) {
        console.error(error);
        for (const timer of progressTimers) clearInterval(timer);
        progressTimers.clear();
        splash.classList.remove('is-loading');
        splash.classList.add('is-failed');
        const webGpuUnavailable = !window.isSecureContext || !navigator.gpu;
        bootTitle.textContent = webGpuUnavailable ? 'WebGPU is required' : 'Unable to start PocketDesk';
        bootMessage.textContent = webGpuUnavailable
            ? 'PocketDesk needs a browser with WebGPU enabled.'
            : 'Your workspace could not finish loading.';
        bootDetail.textContent = webGpuUnavailable
            ? 'Use a current WebGPU-capable browser over HTTPS or localhost.'
            : 'Reload the page to try again.';
        bootError.textContent = webGpuUnavailable ? '' : (error?.message ?? String(error));
    }
}

boot();
