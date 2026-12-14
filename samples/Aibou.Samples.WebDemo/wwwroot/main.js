import { dotnet } from './_framework/dotnet.js';
import * as aibouWebGpu from './aibou-webgpu.js';

// Workaround for .NET 11 MT-WASM passing SharedArrayBuffer-backed views into TextDecoder.decode().
if (typeof SharedArrayBuffer !== 'undefined') {
    const origDecode = TextDecoder.prototype.decode;
    TextDecoder.prototype.decode = function (input, options) {
        if (input && ArrayBuffer.isView(input) && input.buffer instanceof SharedArrayBuffer) {
            return origDecode.call(this, input.slice(), options);
        }
        return origDecode.call(this, input, options);
    };
}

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
    distance = Math.max(1.5, Math.min(65.0, distance + e.deltaY * 0.015));
}, { passive: false });

async function boot() {
    try {
        fitCanvas();
        statusEl.textContent = 'Initializing WebGPU...';
        const adapterName = await aibouWebGpu.initWebGpu(canvas);
        adapterEl.textContent = adapterName;

        statusEl.textContent = 'Booting .NET 11 MT-WASM...';
        const { setModuleImports, getAssemblyExports, getConfig } = await dotnet
            .withConfig({ pthreadPoolInitialSize: 12 })
            .create();
        setModuleImports('aibouWebGpu', aibouWebGpu);

        const config = getConfig();
        const exports = await getAssemblyExports(config.mainAssemblyName);
        const app = exports.Aibou.Samples.WebDemo.WebDemoApp;

        await app.Initialize(canvas.width, canvas.height);
        const cores = await app.GetProcessorCount();
        statusEl.textContent = `Running (.NET 11 MT-WASM: ${cores} cores, SAB=${window.crossOriginIsolated}, Jolt 3D)`;

        // Present WebGPU frames synchronously inside rAF so MT-WASM worker ticks never cause blank vsync flashes.
        aibouWebGpu.setDeferredPresent(true);

        // Fetch Seed-san.vrm asynchronously in the background if served alongside the app.
        fetch('./assets/Seed-san.vrm')
            .then((res) => (res.ok ? res.arrayBuffer() : null))
            .then((buf) => (buf ? app.RegisterVrmBytes(new Uint8Array(buf)) : null))
            .catch(() => { /* Optional asset; MToon fallback renders cleanly without it. */ });

        const syncCameraFromScene = async () => {
            yaw = await app.GetCameraYaw();
            pitch = await app.GetCameraPitch();
            distance = await app.GetCameraDistance();
        };

        const selectScene = async (sceneIdx) => {
            await app.SelectScene(sceneIdx);
            await syncCameraFromScene();
            autoOrbit = true;
        };

        await syncCameraFromScene();

        // Wire HUD controls
        document.getElementById('btn-lights').onclick = () => selectScene(0);
        document.getElementById('btn-shader').onclick = () => selectScene(1);
        document.getElementById('btn-jolt').onclick = () => selectScene(2);
        document.getElementById('btn-anime').onclick = () => selectScene(3);
        document.getElementById('btn-swarm').onclick = () => selectScene(4);
        document.getElementById('btn-vfx').onclick = () => selectScene(5);
        document.getElementById('btn-next').onclick = async () => {
            await app.NextScene();
            await syncCameraFromScene();
            autoOrbit = true;
        };
        document.getElementById('btn-action').onclick = () => app.TriggerPrimaryAction();
        document.getElementById('btn-pause').onclick = () => app.TogglePause();
        document.getElementById('btn-reset').onclick = async () => {
            await app.ResetCamera();
            await syncCameraFromScene();
            autoOrbit = true;
        };

        let lastTime = performance.now();
        let fpsAccum = 0;
        let fpsFrames = 0;
        let lastHud = lastTime;
        let stepping = false;
        let latestCsMs = 0;
        let latestEntities = 0;
        let latestSceneName = 'Clustered Lights';

        // Kick off initial frame so the very first rAF has a command stream ready.
        latestCsMs = await app.StepFrame(1 / 60, yaw, pitch, distance, canvas.width, canvas.height);
        latestEntities = await app.GetEntityCount();
        latestSceneName = await app.GetActiveSceneName();

        function frame(now) {
            const dt = Math.min((now - lastTime) / 1000, 0.05);
            lastTime = now;
            if (autoOrbit) yaw += dt * 0.18;

            fitCanvas();

            // Synchronously present the latest WebGPU command buffer inside rAF -> 0 black frames ever!
            aibouWebGpu.presentLatestFrame();

            if (!stepping) {
                stepping = true;
                app.StepFrame(dt, yaw, pitch, distance, canvas.width, canvas.height)
                    .then((ms) => { latestCsMs = ms; return Promise.all([app.GetEntityCount(), app.GetActiveSceneName()]); })
                    .then(([cnt, sceneName]) => { latestEntities = cnt; latestSceneName = sceneName; })
                    .finally(() => { stepping = false; });
            }

            fpsAccum += dt;
            fpsFrames++;
            if (now - lastHud >= 250) {
                const fps = fpsAccum > 0 ? Math.round(fpsFrames / fpsAccum) : 0;
                statsEl.textContent = `${latestSceneName}  |  ${latestEntities.toLocaleString()} Entities  |  ${fps} FPS  |  Tick: ${latestCsMs.toFixed(2)} ms  |  ${canvas.width}x${canvas.height}`;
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
