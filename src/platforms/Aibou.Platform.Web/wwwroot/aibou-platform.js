// Aibou Web Platform cursor capture and Pointer Lock module.
// CursorMode values: 0 = Normal, 1 = Hidden, 2 = Captured.
const armedCanvases = new Map();
const contentCacheName = 'aibou-content-v1';
const maxBundleHashAttempts = 2;
let cachedInterop = null;
export async function fetchCachedBundle(url, expectedSha256, requestId, timeoutMilliseconds) {
    try {
        const interop = await resolveInterop();
        if (!interop)
            throw new Error('Aibou Web Platform exports are unavailable.');
        const cache = await caches.open(contentCacheName);
        const request = new Request(url);
        let response = await cache.match(request);
        const hadCachedResponse = response !== undefined;
        let responseToCache;
        let bytes = response ? new Uint8Array(await response.arrayBuffer()) : null;
        if (bytes && !(await matchesHash(bytes, expectedSha256))) {
            await cache.delete(request);
            response = undefined;
            bytes = null;
        }
        const networkAttempts = response ? 0 : maxBundleHashAttempts - Number(hadCachedResponse);
        for (let attempt = 0; attempt < networkAttempts; attempt++) {
            response = await fetch(url, { signal: AbortSignal.timeout(timeoutMilliseconds) });
            if (!response.ok)
                throw new Error(`${url}: HTTP ${response.status}`);
            responseToCache = response.clone();
            bytes = new Uint8Array(await response.arrayBuffer());
            if (await matchesHash(bytes, expectedSha256))
                break;
            await cache.delete(request);
            if (attempt + 1 === networkAttempts) {
                throw new Error(`${url}: SHA-256 mismatch after retry.`);
            }
        }
        if (!bytes || !(await matchesHash(bytes, expectedSha256))) {
            throw new Error(`${url}: SHA-256 mismatch.`);
        }
        if (responseToCache)
            await cache.put(request, responseToCache);
        interop.OnBundleFetched(requestId, bytes);
    }
    catch (error) {
        const interop = await resolveInterop();
        if (!interop)
            throw error;
        interop.OnBundleFetchFailed(requestId, error instanceof Error ? error.message : String(error));
    }
}
export async function pruneContentCache(referencedUrls) {
    const cache = await caches.open(contentCacheName);
    const referenced = new Set(referencedUrls.map(url => new URL(url, document.baseURI).href));
    for (const request of await cache.keys()) {
        if (!referenced.has(request.url))
            await cache.delete(request);
    }
}
async function matchesHash(bytes, expectedSha256) {
    const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes));
    const actual = Array.from(digest, value => value.toString(16).padStart(2, '0')).join('');
    return actual.toLowerCase() === expectedSha256.toLowerCase();
}
async function resolveInterop() {
    if (cachedInterop)
        return cachedInterop;
    const runtime = globalThis.getDotnetRuntime?.(0);
    if (!runtime || typeof runtime.getAssemblyExports !== 'function')
        return null;
    try {
        const exports = await runtime.getAssemblyExports('Aibou.Platform.Web');
        cachedInterop = exports?.Aibou?.Platform?.Web?.WebPlatformInterop || null;
        return cachedInterop;
    }
    catch {
        return null;
    }
}
function requestLockWithFallback(canvas) {
    if (!canvas || document.pointerLockElement === canvas)
        return;
    try {
        const result = canvas.requestPointerLock({ unadjustedMovement: true });
        if (result && typeof result.catch === 'function') {
            result.catch(() => {
                try {
                    canvas.requestPointerLock();
                }
                catch { /* ignore */ }
            });
        }
    }
    catch {
        try {
            canvas.requestPointerLock();
        }
        catch { /* ignore */ }
    }
}
export function attachPlatformCanvas(canvas, callbacks) {
    if (!canvas || armedCanvases.has(canvas.id))
        return;
    const state = {
        mode: 0,
        listeners: new AbortController(),
        callbacks: callbacks || {}
    };
    const options = { signal: state.listeners.signal };
    const accessibilityQueries = [
        globalThis.matchMedia?.('(prefers-reduced-motion: reduce)'),
        globalThis.matchMedia?.('(prefers-contrast: more)'),
        globalThis.matchMedia?.('(forced-colors: active)')
    ];
    const reportAccessibilitySettings = () => {
        if (state.listeners.signal.aborted)
            return;
        const [reducedMotion, preferredContrast, forcedColors] = accessibilityQueries;
        const dpiScale = Number.isFinite(window.devicePixelRatio) && window.devicePixelRatio > 0
            ? window.devicePixelRatio
            : 1;
        const rootFontSize = Number.parseFloat(globalThis.getComputedStyle?.(document.documentElement)?.fontSize ?? '16');
        const textScaleFactor = Number.isFinite(rootFontSize) && rootFontSize > 0
            ? rootFontSize / 16
            : 1;
        const highContrast = !!(preferredContrast?.matches || forcedColors?.matches);
        if (state.callbacks.onAccessibilitySettingsChanged) {
            state.callbacks.onAccessibilitySettingsChanged(dpiScale, textScaleFactor, !!reducedMotion?.matches, highContrast, 0);
        }
        else if (cachedInterop) {
            cachedInterop.OnAccessibilitySettingsChanged?.(dpiScale, textScaleFactor, !!reducedMotion?.matches, highContrast, 0);
        }
    };
    armedCanvases.set(canvas.id, state);
    for (const query of accessibilityQueries) {
        query?.addEventListener?.('change', reportAccessibilitySettings, options);
    }
    window.addEventListener('resize', reportAccessibilitySettings, options);
    if (state.callbacks.onAccessibilitySettingsChanged || cachedInterop) {
        reportAccessibilitySettings();
    }
    else {
        resolveInterop().then(reportAccessibilitySettings);
    }
    canvas.addEventListener('pointerdown', () => {
        if (state.mode === 2 && document.pointerLockElement !== canvas) {
            requestLockWithFallback(canvas);
        }
    }, options);
    canvas.addEventListener('pointermove', (e) => {
        if (state.callbacks.onPointerMove) {
            state.callbacks.onPointerMove(e.clientX, e.clientY, e.movementX || 0, e.movementY || 0);
        }
        else if (cachedInterop) {
            cachedInterop.OnPointerMove(e.clientX, e.clientY, e.movementX || 0, e.movementY || 0);
        }
    }, options);
    document.addEventListener('pointerlockchange', () => {
        const locked = document.pointerLockElement === canvas;
        if (state.callbacks.onPointerLockChanged) {
            state.callbacks.onPointerLockChanged(locked);
        }
        else if (cachedInterop) {
            cachedInterop.OnPointerLockChanged(locked);
        }
    }, options);
    window.addEventListener('focus', () => {
        if (state.callbacks.onFocusChanged) {
            state.callbacks.onFocusChanged(true);
        }
        else if (cachedInterop) {
            cachedInterop.OnFocusChanged(true);
        }
    }, options);
    window.addEventListener('blur', () => {
        if (state.callbacks.onFocusChanged) {
            state.callbacks.onFocusChanged(false);
        }
        else if (cachedInterop) {
            cachedInterop.OnFocusChanged(false);
        }
    }, options);
}
export function detach(canvasElementId) {
    armedCanvases.get(canvasElementId)?.listeners.abort();
    armedCanvases.delete(canvasElementId);
    if (document.pointerLockElement?.id === canvasElementId)
        document.exitPointerLock();
}
export function attach(canvasElementId) {
    resolveInterop();
    const canvas = document.getElementById(canvasElementId);
    if (!(canvas instanceof HTMLCanvasElement))
        throw new Error(`Canvas '${canvasElementId}' not found.`);
    attachPlatformCanvas(canvas, {});
}
export function setCursorMode(canvasElementId, cursorMode) {
    const canvas = document.getElementById(canvasElementId);
    let state = armedCanvases.get(canvasElementId);
    if (!state && canvas instanceof HTMLCanvasElement) {
        attachPlatformCanvas(canvas, {});
        state = armedCanvases.get(canvasElementId);
    }
    if (state) {
        state.mode = cursorMode;
    }
    if (!(canvas instanceof HTMLCanvasElement))
        return;
    if (cursorMode === 0) {
        canvas.style.cursor = 'default';
        if (document.pointerLockElement === canvas && document.exitPointerLock) {
            document.exitPointerLock();
        }
    }
    else if (cursorMode === 1) {
        canvas.style.cursor = 'none';
        if (document.pointerLockElement === canvas && document.exitPointerLock) {
            document.exitPointerLock();
        }
    }
    else if (cursorMode === 2) {
        canvas.style.cursor = 'none';
    }
}
export async function readClipboardText() {
    if (!navigator.clipboard?.readText)
        throw new Error('Browser clipboard read access is unavailable.');
    return await navigator.clipboard.readText();
}
export async function writeClipboardText(text) {
    if (!navigator.clipboard?.writeText)
        throw new Error('Browser clipboard write access is unavailable.');
    await navigator.clipboard.writeText(text);
}
