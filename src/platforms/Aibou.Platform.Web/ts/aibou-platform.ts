// Aibou Web Platform cursor capture and Pointer Lock module.
// CursorMode values: 0 = Normal, 1 = Hidden, 2 = Captured.

interface PlatformCallbacks {
    onPointerMove?: (x: number, y: number, dx: number, dy: number) => void;
    onPointerLockChanged?: (locked: boolean) => void;
    onFocusChanged?: (focused: boolean) => void;
    onAccessibilitySettingsChanged?: (dpiScale: number, textScaleFactor: number, prefersReducedMotion: boolean, highContrast: boolean, colorBlindFilterMode: number) => void;
}

interface PlatformInterop {
    OnPointerMove(x: number, y: number, dx: number, dy: number): void;
    OnPointerLockChanged(locked: boolean): void;
    OnFocusChanged(focused: boolean): void;
    OnAccessibilitySettingsChanged(dpiScale: number, textScaleFactor: number, prefersReducedMotion: boolean, highContrast: boolean, colorBlindFilterMode: number): void;
    OnAccessibilityAction(json: string): boolean;
    OnAccessibilityTextEdit(json: string): boolean;
    OnBundleFetched(requestId: number, bytes: Uint8Array): void;
    OnBundleFetchFailed(requestId: number, message: string): void;
}

interface AccessibilityRect {
    x: number;
    y: number;
    width: number;
    height: number;
}

interface AccessibilityNode {
    stableId: string;
    id: string;
    role: number;
    label: string;
    value: string;
    states: number;
    actions: number;
    bounds: AccessibilityRect;
    headingLevel: number;
    politeness: number;
    flowDirection: number;
    children: AccessibilityNode[];
}

interface AccessibilityTree {
    version: string;
    root: AccessibilityNode | null;
}

interface AccessibilityTextInput {
    treeVersion: string;
    stableId: string;
    text: string;
    selectionStart: number;
    selectionLength: number;
    compositionText: string;
    compositionStart: number;
    compositionLength: number;
    caretBounds: AccessibilityRect;
}

interface AccessibilityState {
    canvas: HTMLCanvasElement;
    host: HTMLDivElement;
    treeRoot: HTMLDivElement;
    liveRegion: HTMLDivElement;
    listeners: AbortController;
    elements: Map<string, HTMLElement>;
    tree: AccessibilityTree;
    textInput: AccessibilityTextInput | null;
    resizeObserver?: ResizeObserver;
    suppressFocusAction: boolean;
}

interface DotnetRuntime {
    getAssemblyExports(name: string): Promise<{
        Aibou?: { Platform?: { Web?: { WebPlatformInterop?: PlatformInterop } } };
    }>;
}

interface DotnetGlobal {
    getDotnetRuntime?: (index: number) => DotnetRuntime | null;
}

const armedCanvases = new Map<string, { mode: number; callbacks: PlatformCallbacks; listeners: AbortController }>();
const accessibilityHosts = new Map<string, AccessibilityState>();
const contentCacheName = 'aibou-content-v1';
const maxBundleHashAttempts = 2;
let cachedInterop: PlatformInterop | null = null;

export async function fetchCachedBundle(url: string, expectedSha256: string, requestId: number, timeoutMilliseconds: number) {
    try {
        const interop = await resolveInterop();
        if (!interop) throw new Error('Aibou Web Platform exports are unavailable.');
        const cache = await caches.open(contentCacheName);
        const request = new Request(url);
        let response = await cache.match(request);
        const hadCachedResponse = response !== undefined;
        let responseToCache: Response | undefined;
        let bytes = response ? new Uint8Array(await response.arrayBuffer()) : null;
        if (bytes && !(await matchesHash(bytes, expectedSha256))) {
            await cache.delete(request);
            response = undefined;
            bytes = null;
        }

        const networkAttempts = response ? 0 : maxBundleHashAttempts - Number(hadCachedResponse);
        for (let attempt = 0; attempt < networkAttempts; attempt++) {
            response = await fetch(url, { signal: AbortSignal.timeout(timeoutMilliseconds) });
            if (!response.ok) throw new Error(`${url}: HTTP ${response.status}`);
            responseToCache = response.clone();
            bytes = new Uint8Array(await response.arrayBuffer());
            if (await matchesHash(bytes, expectedSha256)) break;
            await cache.delete(request);
            if (attempt + 1 === networkAttempts) {
                throw new Error(`${url}: SHA-256 mismatch after retry.`);
            }
        }

        if (!bytes || !(await matchesHash(bytes, expectedSha256))) {
            throw new Error(`${url}: SHA-256 mismatch.`);
        }
        if (responseToCache) await cache.put(request, responseToCache);
        interop.OnBundleFetched(requestId, bytes);
    } catch (error) {
        const interop = await resolveInterop();
        if (!interop) throw error;
        interop.OnBundleFetchFailed(requestId, error instanceof Error ? error.message : String(error));
    }
}

export async function pruneContentCache(referencedUrls: string[]) {
    const cache = await caches.open(contentCacheName);
    const referenced = new Set(referencedUrls.map(url => new URL(url, document.baseURI).href));
    for (const request of await cache.keys()) {
        if (!referenced.has(request.url)) await cache.delete(request);
    }
}

async function matchesHash(bytes: Uint8Array<ArrayBuffer>, expectedSha256: string) {
    const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes));
    const actual = Array.from(digest, value => value.toString(16).padStart(2, '0')).join('');
    return actual.toLowerCase() === expectedSha256.toLowerCase();
}

async function resolveInterop() {
    if (cachedInterop) return cachedInterop;
    const runtime = (globalThis as DotnetGlobal).getDotnetRuntime?.(0);
    if (!runtime || typeof runtime.getAssemblyExports !== 'function') return null;
    try {
        const exports = await runtime.getAssemblyExports('Aibou.Platform.Web');
        cachedInterop = exports?.Aibou?.Platform?.Web?.WebPlatformInterop || null;
        return cachedInterop;
    } catch {
        return null;
    }
}

function requestLockWithFallback(canvas: HTMLCanvasElement) {
    if (!canvas || document.pointerLockElement === canvas) return;
    try {
        const result = canvas.requestPointerLock({ unadjustedMovement: true });
        if (result && typeof result.catch === 'function') {
            result.catch(() => {
                try { canvas.requestPointerLock(); } catch { /* ignore */ }
            });
        }
    } catch {
        try { canvas.requestPointerLock(); } catch { /* ignore */ }
    }
}

export function attachPlatformCanvas(canvas: HTMLCanvasElement, callbacks: PlatformCallbacks) {
    if (!canvas || armedCanvases.has(canvas.id)) return;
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
    ] as const;
    const reportAccessibilitySettings = () => {
        if (state.listeners.signal.aborted) return;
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
            state.callbacks.onAccessibilitySettingsChanged(
                dpiScale,
                textScaleFactor,
                !!reducedMotion?.matches,
                highContrast,
                0);
        } else if (cachedInterop) {
            cachedInterop.OnAccessibilitySettingsChanged?.(
                dpiScale,
                textScaleFactor,
                !!reducedMotion?.matches,
                highContrast,
                0);
        }
    };
    armedCanvases.set(canvas.id, state);
    for (const query of accessibilityQueries) {
        query?.addEventListener?.('change', reportAccessibilitySettings, options);
    }
    window.addEventListener('resize', reportAccessibilitySettings, options);
    if (state.callbacks.onAccessibilitySettingsChanged || cachedInterop) {
        reportAccessibilitySettings();
    } else {
        resolveInterop().then(reportAccessibilitySettings);
    }

    canvas.addEventListener('pointerdown', () => {
        if (state.mode === 2 && document.pointerLockElement !== canvas) {
            requestLockWithFallback(canvas);
        }
    }, options);

    canvas.addEventListener('pointermove', (e: PointerEvent) => {
        if (state.callbacks.onPointerMove) {
            state.callbacks.onPointerMove(e.clientX, e.clientY, e.movementX || 0, e.movementY || 0);
        } else if (cachedInterop) {
            cachedInterop.OnPointerMove(e.clientX, e.clientY, e.movementX || 0, e.movementY || 0);
        }
    }, options);

    document.addEventListener('pointerlockchange', () => {
        const locked = document.pointerLockElement === canvas;
        if (state.callbacks.onPointerLockChanged) {
            state.callbacks.onPointerLockChanged(locked);
        } else if (cachedInterop) {
            cachedInterop.OnPointerLockChanged(locked);
        }
    }, options);

    window.addEventListener('focus', () => {
        if (state.callbacks.onFocusChanged) {
            state.callbacks.onFocusChanged(true);
        } else if (cachedInterop) {
            cachedInterop.OnFocusChanged(true);
        }
    }, options);

    window.addEventListener('blur', () => {
        if (state.callbacks.onFocusChanged) {
            state.callbacks.onFocusChanged(false);
        } else if (cachedInterop) {
            cachedInterop.OnFocusChanged(false);
        }
    }, options);
}

export function detach(canvasElementId: string) {
    detachAccessibility(canvasElementId);
    armedCanvases.get(canvasElementId)?.listeners.abort();
    armedCanvases.delete(canvasElementId);
    if (document.pointerLockElement?.id === canvasElementId) document.exitPointerLock();
}

const accessibilityRoleNames = new Map<number, string>([
    [1, 'group'], [3, 'button'], [4, 'slider'], [5, 'heading'],
    [6, 'link'], [7, 'status'], [8, 'textbox']
]);

function accessibilityElement(node: AccessibilityNode): HTMLElement {
    switch (node.role) {
        case 3: return document.createElement('button');
        case 4: {
            const slider = document.createElement('input');
            slider.type = 'range';
            return slider;
        }
        case 6: return document.createElement('a');
        case 8: return document.createElement('textarea');
        case 5: return document.createElement(`h${Math.min(6, Math.max(1, node.headingLevel || 1))}`);
        default: return document.createElement('div');
    }
}

function setAccessibilityBounds(element: HTMLElement, bounds: AccessibilityRect, scaleX: number, scaleY: number) {
    const style = element.style;
    style.position = 'absolute';
    style.left = `${bounds.x * scaleX}px`;
    style.top = `${bounds.y * scaleY}px`;
    style.width = `${Math.max(1, bounds.width * scaleX)}px`;
    style.height = `${Math.max(1, bounds.height * scaleY)}px`;
}

function setAccessibilityState(element: HTMLElement, states: number) {
    const set = (name: string, value: boolean) => {
        if (value) element.setAttribute(name, 'true');
        else element.removeAttribute(name);
    };
    set('aria-disabled', (states & 1) !== 0);
    set('aria-pressed', (states & 8) !== 0);
    set('aria-selected', (states & 16) !== 0);
    set('aria-checked', (states & 32) !== 0);
    if ((states & 64) !== 0) element.setAttribute('aria-expanded', 'true');
    else if ((states & 128) !== 0) element.setAttribute('aria-expanded', 'false');
    else element.removeAttribute('aria-expanded');
    set('aria-readonly', (states & 256) !== 0);
    set('aria-required', (states & 512) !== 0);
    set('aria-invalid', (states & 1024) !== 0);
    set('aria-busy', (states & 2048) !== 0);
    set('data-aibou-focused', (states & 2) !== 0);
    set('data-aibou-hovered', (states & 4) !== 0);
    if ('disabled' in element) {
        (element as HTMLButtonElement | HTMLInputElement | HTMLTextAreaElement).disabled = (states & 1) !== 0;
    }
    if (element instanceof HTMLTextAreaElement || element instanceof HTMLInputElement) {
        element.readOnly = (states & 256) !== 0;
        element.required = (states & 512) !== 0;
    }
}

function visitAccessibilityNode(state: AccessibilityState, node: AccessibilityNode, parent: HTMLElement, scaleX: number, scaleY: number) {
    const element = accessibilityElement(node);
    element.dataset['aibouStableId'] = node.stableId;
    element.id = `${state.canvas.id}-aibou-${node.stableId}`;
    const roleName = accessibilityRoleNames.get(node.role);
    if (roleName) element.setAttribute('role', roleName);
    if (node.role === 5) element.setAttribute('aria-level', String(Math.min(6, Math.max(1, node.headingLevel || 1))));
    if (node.role === 7) {
        element.setAttribute('aria-live', node.politeness === 2 ? 'assertive' : node.politeness === 1 ? 'polite' : 'off');
        element.setAttribute('aria-atomic', 'true');
    }
    if (node.label) element.setAttribute('aria-label', node.label);
    if (node.flowDirection === 1) element.setAttribute('dir', 'ltr');
    if (node.flowDirection === 2) element.setAttribute('dir', 'rtl');
    if (node.id) element.dataset['aibouId'] = node.id;
    if (node.role === 3) (element as HTMLButtonElement).type = 'button';
    if (node.role === 6) (element as HTMLAnchorElement).href = '#';
    if (node.role === 8) {
        (element as HTMLTextAreaElement).value = node.value;
        (element as HTMLTextAreaElement).wrap = 'off';
    } else if (node.role === 4) {
        (element as HTMLInputElement).value = node.value;
        element.setAttribute('aria-valuenow', node.value);
    } else {
        element.textContent = node.value || node.label;
    }
    setAccessibilityState(element, node.states);
    const canFocus = (node.actions & 2) !== 0 || node.role === 8;
    element.tabIndex = canFocus ? 0 : -1;
    setAccessibilityBounds(element, node.bounds, scaleX, scaleY);
    element.style.pointerEvents = 'none';
    element.style.opacity = '0.001';
    element.style.color = 'transparent';
    element.style.background = 'transparent';
    element.style.border = '0';
    element.style.padding = '0';
    element.style.margin = '0';
    element.style.overflow = 'hidden';
    element.style.resize = 'none';
    if (node.role === 3 || node.role === 6) {
        element.addEventListener('click', event => {
            if ((node.states & 1) !== 0) {
                event.preventDefault();
                return;
            }
            if (node.role === 6) event.preventDefault();
            if ((node.actions & 1) !== 0) void dispatchAccessibilityAction(state, node, 1);
        }, { signal: state.listeners.signal });
    }
    element.addEventListener('focus', () => {
        if (state.suppressFocusAction) return;
        if ((node.actions & 2) !== 0) void dispatchAccessibilityAction(state, node, 2);
    }, { signal: state.listeners.signal });
    if (node.role === 4) {
        element.addEventListener('input', () => {
            if ((node.actions & 4) !== 0) {
                void dispatchAccessibilityAction(state, node, 4, (element as HTMLInputElement).value);
            }
        }, { signal: state.listeners.signal });
    }
    if (node.role === 8) wireNativeTextInput(state, node, element as HTMLTextAreaElement);
    state.elements.set(node.stableId, element);
    parent.append(element);
    for (const child of node.children) visitAccessibilityNode(state, child, element, scaleX, scaleY);
}

function dispatchAccessibilityAction(state: AccessibilityState, node: AccessibilityNode, action: number, value?: string) {
    void resolveInterop().then(interop => {
        if (!interop || accessibilityHosts.get(state.canvas.id) !== state) return;
        const request: { treeVersion: string; stableId: string; action: number; value?: string } = {
            treeVersion: state.tree.version,
            stableId: node.stableId,
            action
        };
        if (value !== undefined) request.value = value;
        try {
            interop.OnAccessibilityAction(JSON.stringify(request));
        } catch { }
    });
}

function dispatchTextEdit(state: AccessibilityState, node: AccessibilityNode, textarea: HTMLTextAreaElement, kind: number) {
    const input = state.textInput;
    if (!input || input.stableId !== node.stableId) return;
    const payload = {
        treeVersion: state.tree.version,
        stableId: node.stableId,
        text: textarea.value,
        selectionStart: textarea.selectionStart,
        selectionLength: textarea.selectionEnd - textarea.selectionStart,
        compositionText: input.compositionText,
        compositionStart: input.compositionStart,
        compositionLength: input.compositionLength,
        kind
    };
    void resolveInterop().then(interop => {
        if (!interop || accessibilityHosts.get(state.canvas.id) !== state) return;
        try {
            interop.OnAccessibilityTextEdit(JSON.stringify(payload));
        } catch { }
    });
}

function wireNativeTextInput(state: AccessibilityState, node: AccessibilityNode, textarea: HTMLTextAreaElement) {
    textarea.addEventListener('compositionstart', () => {
        const input = state.textInput;
        if (!input || input.stableId !== node.stableId) return;
        input.compositionStart = textarea.selectionStart;
        input.compositionText = '';
        input.compositionLength = 0;
    }, { signal: state.listeners.signal });
    textarea.addEventListener('compositionupdate', event => {
        const input = state.textInput;
        if (!input || input.stableId !== node.stableId) return;
        input.compositionText = (event as CompositionEvent).data;
        input.compositionLength = input.compositionText.length;
        dispatchTextEdit(state, node, textarea, 0);
    }, { signal: state.listeners.signal });
    textarea.addEventListener('input', () => dispatchTextEdit(state, node, textarea, 0), { signal: state.listeners.signal });
    textarea.addEventListener('compositionend', event => {
        const input = state.textInput;
        if (!input || input.stableId !== node.stableId) return;
        const kind = (event as CompositionEvent).data ? 1 : 2;
        input.compositionText = '';
        input.compositionLength = 0;
        dispatchTextEdit(state, node, textarea, kind);
    }, { signal: state.listeners.signal });
    const selectionChanged = () => dispatchTextEdit(state, node, textarea, 3);
    textarea.addEventListener('select', selectionChanged, { signal: state.listeners.signal });
    textarea.addEventListener('keyup', selectionChanged, { signal: state.listeners.signal });
}

function renderAccessibilityTree(state: AccessibilityState, tree: AccessibilityTree) {
    const focusedId = (document.activeElement as HTMLElement | null)?.dataset?.['aibouStableId'];
    const rect = state.canvas.getBoundingClientRect();
    const scaleX = state.canvas.width > 0 ? rect.width / state.canvas.width : 1;
    const scaleY = state.canvas.height > 0 ? rect.height / state.canvas.height : 1;
    state.tree = tree;
    state.elements.clear();
    state.treeRoot.replaceChildren();
    if (tree.root) visitAccessibilityNode(state, tree.root, state.treeRoot, scaleX, scaleY);
    if (state.textInput) {
        const active = state.elements.get(state.textInput.stableId);
        if (!(active instanceof HTMLTextAreaElement)) return false;
        applyTextInputSnapshot(state, active, state.textInput);
    }
    const targetId = (focusedId && state.elements.has(focusedId)
        ? focusedId
        : findFocusedAccessibilityNode(tree.root)?.stableId);
    const replacement = targetId ? state.elements.get(targetId) : undefined;
    if (replacement) {
        state.suppressFocusAction = true;
        replacement.focus();
        state.suppressFocusAction = false;
    }
    return true;
}

function findFocusedAccessibilityNode(node: AccessibilityNode | null): AccessibilityNode | null {
    if (!node) return null;
    if ((node.states & 2) !== 0) return node;
    for (const child of node.children) {
        const found = findFocusedAccessibilityNode(child);
        if (found) return found;
    }
    return null;
}

function positionAccessibilityHost(state: AccessibilityState) {
    const rect = state.canvas.getBoundingClientRect();
    state.host.style.left = `${rect.left}px`;
    state.host.style.top = `${rect.top}px`;
    state.host.style.width = `${rect.width}px`;
    state.host.style.height = `${rect.height}px`;
    state.host.style.display = rect.width > 0 && rect.height > 0 ? 'block' : 'none';
}

function applyTextInputSnapshot(state: AccessibilityState, textarea: HTMLTextAreaElement, input: AccessibilityTextInput) {
    textarea.value = input.text;
    const start = Math.max(0, Math.min(input.selectionStart, textarea.value.length));
    const end = Math.max(start, Math.min(start + input.selectionLength, textarea.value.length));
    textarea.setSelectionRange(start, end);
    const rect = state.canvas.getBoundingClientRect();
    const scaleX = state.canvas.width > 0 ? rect.width / state.canvas.width : 1;
    const scaleY = state.canvas.height > 0 ? rect.height / state.canvas.height : 1;
    setAccessibilityBounds(textarea, input.caretBounds, scaleX, scaleY);
    textarea.style.height = `${Math.max(16, input.caretBounds.height * scaleY)}px`;
    if (document.activeElement !== textarea) {
        state.suppressFocusAction = true;
        textarea.focus();
        state.suppressFocusAction = false;
    }
}

export function attachAccessibility(canvasElementId: string, treeJson: string) {
    if (accessibilityHosts.has(canvasElementId)) return false;
    const canvas = document.getElementById(canvasElementId);
    if (!(canvas instanceof HTMLCanvasElement)) return false;
    let tree: AccessibilityTree;
    try {
        tree = JSON.parse(treeJson) as AccessibilityTree;
        if (!tree || typeof tree.version !== 'string' || (tree.root !== null && typeof tree.root !== 'object')) return false;
    } catch {
        return false;
    }
    const host = document.createElement('div');
    try {
    host.id = `${canvasElementId}-aibou-accessibility`;
    host.setAttribute('data-aibou-accessibility-host', canvasElementId);
    host.style.position = 'fixed';
    host.style.zIndex = '2147483000';
    host.style.pointerEvents = 'none';
    host.style.overflow = 'hidden';
    host.style.margin = '0';
    host.style.padding = '0';
    const treeRoot = document.createElement('div');
    treeRoot.setAttribute('data-aibou-accessibility-tree', '');
    treeRoot.style.position = 'absolute';
    treeRoot.style.left = '0';
    treeRoot.style.top = '0';
    treeRoot.style.width = '100%';
    treeRoot.style.height = '100%';
    treeRoot.style.pointerEvents = 'none';
    const liveRegion = document.createElement('div');
    liveRegion.setAttribute('role', 'status');
    liveRegion.setAttribute('aria-live', 'polite');
    liveRegion.setAttribute('aria-atomic', 'true');
    liveRegion.style.position = 'absolute';
    liveRegion.style.width = '1px';
    liveRegion.style.height = '1px';
    liveRegion.style.overflow = 'hidden';
    liveRegion.style.clipPath = 'inset(50%)';
    liveRegion.style.whiteSpace = 'nowrap';
    host.append(treeRoot, liveRegion);
    document.body.append(host);
    const state: AccessibilityState = {
        canvas, host, treeRoot, liveRegion, listeners: new AbortController(),
        elements: new Map(), tree, textInput: null, suppressFocusAction: false
    };
    accessibilityHosts.set(canvasElementId, state);
    positionAccessibilityHost(state);
    const updatePosition = () => positionAccessibilityHost(state);
    window.addEventListener('resize', updatePosition, { signal: state.listeners.signal });
    window.addEventListener('scroll', updatePosition, { signal: state.listeners.signal, capture: true });
    if (typeof ResizeObserver !== 'undefined') {
        state.resizeObserver = new ResizeObserver(updatePosition);
        state.resizeObserver.observe(canvas);
    }
    treeRoot.addEventListener('keydown', event => {
        const keyboard = event as KeyboardEvent;
        if (keyboard.target instanceof HTMLTextAreaElement || keyboard.altKey || keyboard.ctrlKey || keyboard.metaKey) return;
        const focusable = [...state.elements.values()].filter(element => element.tabIndex >= 0);
        const current = focusable.indexOf(document.activeElement as HTMLElement);
        let next = -1;
        const horizontalStep = state.tree.root?.flowDirection === 2 ? -1 : 1;
        if (keyboard.key === 'ArrowDown') next = current < 0 ? 0 : (current + 1) % focusable.length;
        else if (keyboard.key === 'ArrowRight') next = current < 0 ? 0 : (current + horizontalStep + focusable.length) % focusable.length;
        else if (keyboard.key === 'ArrowUp') next = current < 0 ? focusable.length - 1 : (current - 1 + focusable.length) % focusable.length;
        else if (keyboard.key === 'ArrowLeft') next = current < 0 ? focusable.length - 1 : (current - horizontalStep + focusable.length) % focusable.length;
        else if (keyboard.key === 'Home') next = 0;
        else if (keyboard.key === 'End') next = focusable.length - 1;
        if (next >= 0 && focusable.length > 0) {
            keyboard.preventDefault();
            focusable[next]?.focus();
        }
    }, { signal: state.listeners.signal });
    if (!renderAccessibilityTree(state, tree)) {
        detachAccessibility(canvasElementId);
        return false;
    }
    void resolveInterop();
    return true;
    } catch {
        detachAccessibility(canvasElementId);
        host?.remove();
        return false;
    }
}

export function updateAccessibilityTree(canvasElementId: string, treeJson: string) {
    const state = accessibilityHosts.get(canvasElementId);
    if (!state) return false;
    try {
        const tree = JSON.parse(treeJson) as AccessibilityTree;
        if (!tree || typeof tree.version !== 'string' || (tree.root !== null && typeof tree.root !== 'object')) return false;
        return renderAccessibilityTree(state, tree);
    } catch {
        return false;
    }
}

export function announceAccessibility(canvasElementId: string, announcementJson: string) {
    const state = accessibilityHosts.get(canvasElementId);
    if (!state) return false;
    try {
        const announcement = JSON.parse(announcementJson) as { text: string; politeness: number };
        if (typeof announcement.text !== 'string') return false;
        state.liveRegion.setAttribute('aria-live', announcement.politeness === 2 ? 'assertive' : announcement.politeness === 1 ? 'polite' : 'off');
        state.liveRegion.textContent = '';
        queueMicrotask(() => {
            if (accessibilityHosts.get(canvasElementId) === state) state.liveRegion.textContent = announcement.text;
        });
        return true;
    } catch {
        return false;
    }
}

export function beginAccessibilityTextInput(canvasElementId: string, snapshotJson: string) {
    const state = accessibilityHosts.get(canvasElementId);
    if (!state || state.textInput) return false;
    try {
        const snapshot = JSON.parse(snapshotJson) as AccessibilityTextInput;
        const element = state.elements.get(snapshot.stableId);
        if (snapshot.treeVersion !== state.tree.version ||
            !(element instanceof HTMLTextAreaElement) || element.disabled || element.readOnly) return false;
        state.textInput = snapshot;
        applyTextInputSnapshot(state, element, snapshot);
        return true;
    } catch {
        state.textInput = null;
        return false;
    }
}

export function updateAccessibilityTextInput(canvasElementId: string, snapshotJson: string) {
    const state = accessibilityHosts.get(canvasElementId);
    if (!state || !state.textInput) return false;
    try {
        const snapshot = JSON.parse(snapshotJson) as AccessibilityTextInput;
        if (snapshot.treeVersion !== state.tree.version || snapshot.stableId !== state.textInput.stableId) return false;
        const element = state.elements.get(snapshot.stableId);
        if (!(element instanceof HTMLTextAreaElement) || element.disabled || element.readOnly) return false;
        state.textInput = snapshot;
        applyTextInputSnapshot(state, element, snapshot);
        return true;
    } catch {
        return false;
    }
}

export function endAccessibilityTextInput(canvasElementId: string, stableId: string) {
    const state = accessibilityHosts.get(canvasElementId);
    if (!state || state.textInput?.stableId !== stableId) return;
    const element = state.elements.get(stableId);
    state.textInput = null;
    if (element instanceof HTMLTextAreaElement && document.activeElement === element) element.blur();
    const node = findAccessibilityNode(state.tree.root, stableId);
    if (element && node) {
        const rect = state.canvas.getBoundingClientRect();
        setAccessibilityBounds(
            element,
            node.bounds,
            state.canvas.width > 0 ? rect.width / state.canvas.width : 1,
            state.canvas.height > 0 ? rect.height / state.canvas.height : 1);
    }
}

function findAccessibilityNode(node: AccessibilityNode | null, stableId: string): AccessibilityNode | null {
    if (!node) return null;
    if (node.stableId === stableId) return node;
    for (const child of node.children) {
        const found = findAccessibilityNode(child, stableId);
        if (found) return found;
    }
    return null;
}

export function detachAccessibility(canvasElementId: string) {
    const state = accessibilityHosts.get(canvasElementId);
    if (!state) return;
    state.listeners.abort();
    state.resizeObserver?.disconnect();
    state.host.remove();
    state.elements.clear();
    state.textInput = null;
    accessibilityHosts.delete(canvasElementId);
}

export function attach(canvasElementId: string) {
    resolveInterop();
    const canvas = document.getElementById(canvasElementId);
    if (!(canvas instanceof HTMLCanvasElement)) throw new Error(`Canvas '${canvasElementId}' not found.`);
    attachPlatformCanvas(canvas, {});
}

export function setCursorMode(canvasElementId: string, cursorMode: number) {
    const canvas = document.getElementById(canvasElementId);
    let state = armedCanvases.get(canvasElementId);
    if (!state && canvas instanceof HTMLCanvasElement) {
        attachPlatformCanvas(canvas, {});
        state = armedCanvases.get(canvasElementId);
    }

    if (state) {
        state.mode = cursorMode;
    }
    if (!(canvas instanceof HTMLCanvasElement)) return;

    if (cursorMode === 0) {
        canvas.style.cursor = 'default';
        if (document.pointerLockElement === canvas && document.exitPointerLock) {
            document.exitPointerLock();
        }
    } else if (cursorMode === 1) {
        canvas.style.cursor = 'none';
        if (document.pointerLockElement === canvas && document.exitPointerLock) {
            document.exitPointerLock();
        }
    } else if (cursorMode === 2) {
        canvas.style.cursor = 'none';
    }
}

export async function readClipboardText() {
    if (!navigator.clipboard?.readText) throw new Error('Browser clipboard read access is unavailable.');
    return await navigator.clipboard.readText();
}

export async function writeClipboardText(text: string) {
    if (!navigator.clipboard?.writeText) throw new Error('Browser clipboard write access is unavailable.');
    await navigator.clipboard.writeText(text);
}
