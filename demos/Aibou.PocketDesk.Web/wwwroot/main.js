import { dotnet } from './_framework/dotnet.js';
import * as aibouWebGpu from './_content/Aibou.RHI.WebGpu/aibou-webgpu.js';

const canvas = document.getElementById('aibou-canvas');
const status = document.getElementById('status');

function resize() {
    const ratio = Math.min(window.devicePixelRatio || 1, 2);
    const width = Math.max(320, Math.floor(window.innerWidth * ratio));
    const height = Math.max(240, Math.floor(window.innerHeight * ratio));
    if (canvas.width !== width || canvas.height !== height) {
        canvas.width = width;
        canvas.height = height;
        aibouWebGpu.resizeWebGpu(width, height);
    }
}

async function boot() {
    try {
        resize();
        window.addEventListener('resize', resize);
        await aibouWebGpu.initWebGpu(canvas);
        const runtime = await dotnet.create();
        runtime.setModuleImports('aibouWebGpu', aibouWebGpu);
        const config = runtime.getConfig();
        const exports = await runtime.getAssemblyExports(config.mainAssemblyName);
        const app = exports.PocketDesk.Web.WebPocketDeskApp;
        await app.Initialize(canvas.width, canvas.height);

        const cartUris = ['./Cartridges/MoonHaul.gb', './Cartridges/TideRun.gbc'];
        const extra = new URLSearchParams(location.search).get('cart');
        if (extra) cartUris.push(extra);
        for (const path of cartUris) {
            const response = await fetch(path);
            if (!response.ok) throw new Error(`Cannot load cartridge ${path}: HTTP ${response.status}`);
            await app.RegisterCartridge(path, new Uint8Array(await response.arrayBuffer()));
        }

        aibouWebGpu.setDeferredPresent(true);
        status.textContent = 'PocketDesk — press 1/2/3 or E to load cartridges; right-click drag to orbit';
        let previous = performance.now();
        let stepping = false;
        function frame(now) {
            const dt = Math.min((now - previous) / 1000, .05);
            previous = now;
            resize();
            aibouWebGpu.presentLatestFrame();
            if (!stepping) {
                stepping = true;
                app.StepFrame(dt, canvas.width, canvas.height).finally(() => { stepping = false; });
            }
            requestAnimationFrame(frame);
        }
        requestAnimationFrame(frame);
    } catch (error) {
        console.error(error);
        status.textContent = `PocketDesk failed: ${error?.message ?? error}`;
    }
}

boot();
