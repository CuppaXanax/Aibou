import { dotnet } from './_framework/dotnet.js';
import * as aibouWebGpu from './aibou-webgpu.js';

const canvas = document.getElementById('aibou-canvas');
const statusEl = document.getElementById('status');
const adapterEl = document.getElementById('adapter');
const statsEl = document.getElementById('stats');
const errorEl = document.getElementById('error-banner');

let yaw = 0.55;
let pitch = 0.42;
let distance = 28.0;
let dragging = false;
let lastX = 0;
let lastY = 0;
let autoOrbit = true;

function fitCanvas() {
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const w = Math.max(320, Math.floor(window.innerWidth * dpr));
    const h = Math.max(240, Math.floor(window.innerHeight * dpr));
    if (canvas.width !== w || canvas.height !== h) {
        canvas.width = w;
        canvas.height = h;
        aibouWebGpu.resizeWebGpu(w, h);
    }
}

window.addEventListener('resize', fitCanvas);
canvas.addEventListener('pointerdown', (e) => {
    dragging = true;
    autoOrbit = false;
    lastX = e.clientX;
    lastY = e.clientY;
    canvas.setPointerCapture(e.pointerId);
});
canvas.addEventListener('pointermove', (e) => {
    if (!dragging) return;
    const dx = e.clientX - lastX;
    const dy = e.clientY - lastY;
    lastX = e.clientX;
    lastY = e.clientY;
    yaw -= dx * 0.006;
    pitch = Math.max(-1.25, Math.min(1.25, pitch + dy * 0.006));
});
canvas.addEventListener('pointerup', () => { dragging = false; });
canvas.addEventListener('wheel', (e) => {
    e.preventDefault();
    distance = Math.max(10.0, Math.min(65.0, distance + e.deltaY * 0.02));
}, { passive: false });

async function boot() {
    try {
        fitCanvas();
        statusEl.textContent = 'Initializing WebGPU...';
        const adapterName = await aibouWebGpu.initWebGpu(canvas);
        adapterEl.textContent = adapterName;

        statusEl.textContent = 'Booting .NET 11 WebAssembly...';
        const { setModuleImports, getAssemblyExports, getConfig } = await dotnet
            .withConfig({ pthreadPoolInitialSize: 8 })
            .create();
        setModuleImports('aibouWebGpu', aibouWebGpu);

        const config = getConfig();
        const exports = await getAssemblyExports(config.mainAssemblyName);
        const app = exports.Aibou.Samples.WebDemo.WebDemoApp;

        await app.Initialize(canvas.width, canvas.height);
        const cores = await app.GetProcessorCount();
        statusEl.textContent = `Running (.NET 11 MT-WASM: ${cores} cores, SharedArrayBuffer=${window.crossOriginIsolated})`;

        // Wire HUD controls
        document.getElementById('btn-wave').onclick = () => app.SetPattern(0);
        document.getElementById('btn-vortex').onclick = () => app.SetPattern(1);
        document.getElementById('btn-galaxy').onclick = () => app.SetPattern(2);
        document.getElementById('btn-jolt').onclick = () => { app.SetPattern(3); distance = 22.0; pitch = 0.30; };
        document.getElementById('btn-cannon').onclick = () => app.FireCannonball();
        document.getElementById('btn-pause').onclick = () => app.TogglePause();
        document.getElementById('btn-reset').onclick = () => { yaw = 0.55; pitch = 0.42; distance = 28.0; autoOrbit = true; };

        let lastTime = performance.now();
        let fpsAccum = 0;
        let fpsFrames = 0;
        let lastHud = lastTime;

        async function frame(now) {
            const dt = Math.min((now - lastTime) / 1000, 0.05);
            lastTime = now;
            if (autoOrbit) yaw += dt * 0.18;

            fitCanvas();
            const csMs = await app.StepFrame(dt, yaw, pitch, distance, canvas.width, canvas.height);

            fpsAccum += dt;
            fpsFrames++;
            if (now - lastHud >= 250) {
                const fps = fpsAccum > 0 ? Math.round(fpsFrames / fpsAccum) : 0;
                const activeCount = await app.GetEntityCount();
                statsEl.textContent = `${activeCount.toLocaleString()} Active Entities  |  ${fps} FPS  |  Worker Tick: ${csMs.toFixed(2)} ms  |  ${canvas.width}x${canvas.height}`;
                fpsAccum = 0;
                fpsFrames = 0;
                lastHud = now;
            }
            requestAnimationFrame(frame);
        }
        requestAnimationFrame(frame);
    } catch (err) {
        console.error(err);
        statusEl.textContent = 'Failed';
        errorEl.style.display = 'block';
        errorEl.textContent = String(err.message || err);
    }
}

boot();
