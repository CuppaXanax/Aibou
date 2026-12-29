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
    OnPointerButton(button: number, down: boolean): void;
    OnKey(code: string, down: boolean): void;
    OnWheel(deltaY: number): void;
    OnDragEnter(x: number, y: number, itemsJson: string): number;
    OnDragOver(x: number, y: number, itemsJson: string): number;
    OnDragLeave(): void;
    OnDropStart(): void;
    OnDropFile(name: string, contentType: string, length: number, bytes: Uint8Array): void;
    OnDropComplete(x: number, y: number, effect: number): void;
    OnPointerLockChanged(locked: boolean): void;
    OnFocusChanged(focused: boolean): void;
    OnLocationChanged(path: string): void;
    OnAccessibilitySettingsChanged(dpiScale: number, textScaleFactor: number, prefersReducedMotion: boolean, highContrast: boolean, colorBlindFilterMode: number): void;
    OnAccessibilityAction(json: string): boolean;
    OnAccessibilityTextEdit(json: string): boolean;
    OnBundleFetched(requestId: number, bytes: Uint8Array): Promise<void>;
    OnBundleFetchFailed(requestId: number, message: string): Promise<void>;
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
    nodes: Map<string, AccessibilityNode>;
    nodeListeners: Map<string, AbortController>;
    parentOrigins: Map<string, Pick<AccessibilityRect, 'x' | 'y'>>;
    tree: AccessibilityTree;
    textInput: AccessibilityTextInput | null;
    composing: boolean;
    compositionPendingCommit: boolean;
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
        await interop.OnBundleFetched(requestId, bytes);
    } catch (error) {
        const interop = await resolveInterop();
        if (!interop) throw error;
        await interop.OnBundleFetchFailed(requestId, error instanceof Error ? error.message : String(error));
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
        cursor: 'default',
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

    const canvasPoint = (e: PointerEvent) => {
        const bounds = canvas.getBoundingClientRect();
        const sx = bounds.width > 0 ? canvas.width / bounds.width : 1;
        const sy = bounds.height > 0 ? canvas.height / bounds.height : 1;
        return {
            x: (e.clientX - bounds.left) * sx,
            y: (e.clientY - bounds.top) * sy,
            dx: (e.movementX || 0) * sx,
            dy: (e.movementY || 0) * sy
        };
    };

    canvas.addEventListener('contextmenu', e => e.preventDefault(), options);

    canvas.addEventListener('pointerdown', (e: PointerEvent) => {
        if (state.mode === 2 && document.pointerLockElement !== canvas) {
            requestLockWithFallback(canvas);
        }
        const pt = canvasPoint(e);
        if (cachedInterop) {
            cachedInterop.OnPointerMove(pt.x, pt.y, 0, 0);
            cachedInterop.OnPointerButton(e.button, true);
        }
    }, options);

    window.addEventListener('pointerup', (e: PointerEvent) => {
        cachedInterop?.OnPointerButton(e.button, false);
    }, options);

    canvas.addEventListener('pointermove', (e: PointerEvent) => {
        const pt = canvasPoint(e);
        if (state.callbacks.onPointerMove) {
            state.callbacks.onPointerMove(pt.x, pt.y, pt.dx, pt.dy);
        } else if (cachedInterop) {
            cachedInterop.OnPointerMove(pt.x, pt.y, pt.dx, pt.dy);
        }
    }, options);

    canvas.addEventListener('wheel', (e: WheelEvent) => {
        e.preventDefault();
        cachedInterop?.OnWheel(-(e.deltaY || 0) / 120);
    }, { ...options, passive: false });

    const preventKeys = new Set(['Tab', 'Space', 'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight']);
    window.addEventListener('keydown', (e: KeyboardEvent) => {
        if (preventKeys.has(e.code)) e.preventDefault();
        cachedInterop?.OnKey(e.code, true);
    }, options);

    window.addEventListener('keyup', (e: KeyboardEvent) => {
        cachedInterop?.OnKey(e.code, false);
    }, options);

    const dragPosition = (event: DragEvent) => {
        const bounds = canvas.getBoundingClientRect();
        return { x: event.clientX - bounds.left, y: event.clientY - bounds.top };
    };
    const effectName = (effect: number): DataTransfer['dropEffect'] =>
        effect === 1 ? 'copy' : effect === 2 ? 'move' : effect === 3 ? 'link' : 'none';
    const effectValue = (effect: DataTransfer['dropEffect']) =>
        effect === 'copy' ? 1 : effect === 'move' ? 2 : effect === 'link' ? 3 : 0;
    const dragFiles = (event: DragEvent) => {
        const files = Array.from(event.dataTransfer?.files ?? []);
        return files.length > 0 ? files : Array.from(event.dataTransfer?.items ?? [])
            .filter(item => item.kind === 'file')
            .map(item => item.getAsFile())
            .filter((file): file is File => file !== null);
    };
    const dragItemsJson = (event: DragEvent) => JSON.stringify(dragFiles(event).map(file => ({
        name: file.name,
        type: file.type || 'application/octet-stream',
        size: file.size
    })));
    canvas.addEventListener('dragenter', event => {
        event.preventDefault();
        const position = dragPosition(event);
        event.dataTransfer!.dropEffect = effectName(cachedInterop?.OnDragEnter(position.x, position.y, dragItemsJson(event)) ?? 0);
    }, options);
    canvas.addEventListener('dragover', event => {
        event.preventDefault();
        const position = dragPosition(event);
        event.dataTransfer!.dropEffect = effectName(cachedInterop?.OnDragOver(position.x, position.y, dragItemsJson(event)) ?? 0);
    }, options);
    canvas.addEventListener('dragleave', event => {
        event.preventDefault();
        cachedInterop?.OnDragLeave();
    }, options);
    canvas.addEventListener('drop', event => {
        event.preventDefault();
        const position = dragPosition(event);
        const files = dragFiles(event);
        const effect = effectValue(event.dataTransfer?.dropEffect ?? 'none');
        resolveInterop().then(async interop => {
            if (!interop) return;
            interop.OnDropStart();
            for (const file of files) {
                const supported = /\.(gb|gbc)$/i.test(file.name) && file.size <= 8 * 1024 * 1024;
                const bytes = supported ? new Uint8Array(await file.arrayBuffer()) : new Uint8Array();
                interop.OnDropFile(file.name, file.type || 'application/octet-stream', Math.min(file.size, 0x7fffffff), bytes);
            }
            interop.OnDropComplete(position.x, position.y, effect);
        }).catch(error => console.error('Aibou file drop failed.', error));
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

    window.addEventListener('popstate', () => {
        void resolveInterop().then(interop => interop?.OnLocationChanged(currentPath()));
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

function setAccessibilityBounds(
    element: HTMLElement,
    bounds: AccessibilityRect,
    parentOrigin: Pick<AccessibilityRect, 'x' | 'y'>,
    scaleX: number,
    scaleY: number)
{
    const style = element.style;
    style.position = 'absolute';
    style.left = `${(bounds.x - parentOrigin.x) * scaleX}px`;
    style.top = `${(bounds.y - parentOrigin.y) * scaleY}px`;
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

function accessibilityTag(node: AccessibilityNode) {
    switch (node.role) {
        case 3: return 'button';
        case 4: return 'input';
        case 5: return `h${Math.min(6, Math.max(1, node.headingLevel || 1))}`;
        case 6: return 'a';
        case 8: return 'textarea';
        default: return 'div';
    }
}

function updateAccessibilityNode(state: AccessibilityState, node: AccessibilityNode, element: HTMLElement) {
    element.dataset['aibouStableId'] = node.stableId;
    element.id = `${state.canvas.id}-aibou-${node.stableId}`;
    const roleName = accessibilityRoleNames.get(node.role);
    if (roleName) element.setAttribute('role', roleName);
    else element.removeAttribute('role');
    if (node.role === 5) element.setAttribute('aria-level', String(Math.min(6, Math.max(1, node.headingLevel || 1))));
    else element.removeAttribute('aria-level');
    if (node.role === 7) {
        element.setAttribute('aria-live', node.politeness === 2 ? 'assertive' : node.politeness === 1 ? 'polite' : 'off');
        element.setAttribute('aria-atomic', 'true');
    } else {
        element.removeAttribute('aria-live');
        element.removeAttribute('aria-atomic');
    }
    if (node.label) element.setAttribute('aria-label', node.label);
    else element.removeAttribute('aria-label');
    if (node.flowDirection === 1) element.setAttribute('dir', 'ltr');
    else if (node.flowDirection === 2) element.setAttribute('dir', 'rtl');
    else element.removeAttribute('dir');
    if (node.id) element.dataset['aibouId'] = node.id;
    else delete element.dataset['aibouId'];
    if (node.role === 3) (element as HTMLButtonElement).type = 'button';
    if (node.role === 6) (element as HTMLAnchorElement).href = '#';
    if (node.role === 8) {
        const textarea = element as HTMLTextAreaElement;
        textarea.wrap = 'off';
        if (state.textInput?.stableId !== node.stableId ||
            (!state.composing && !state.compositionPendingCommit)) {
            textarea.value = node.value;
        }
    } else if (node.role === 4) {
        const slider = element as HTMLInputElement;
        slider.type = 'range';
        slider.value = node.value;
        element.setAttribute('aria-valuenow', node.value);
    } else {
        element.removeAttribute('aria-valuenow');
        if ((node.role === 2 || node.role === 7) && node.children.length === 0) {
            element.textContent = node.value || node.label;
        }
    }
    setAccessibilityState(element, node.states);
    element.style.pointerEvents = 'none';
    element.style.opacity = '0.001';
    element.style.color = 'transparent';
    element.style.background = 'transparent';
    element.style.border = '0';
    element.style.padding = '0';
    element.style.margin = '0';
    element.style.overflow = 'hidden';
    element.style.resize = 'none';
    const canFocus = (node.actions & 2) !== 0 || node.role === 8;
    element.tabIndex = canFocus ? 0 : -1;
}

function placeAccessibilityNode(parent: HTMLElement, element: HTMLElement, index: number) {
    if (parent.children[index] !== element) {
        parent.insertBefore(element, parent.children[index] ?? null);
    }
}

function installAccessibilityNodeListeners(state: AccessibilityState, stableId: string, element: HTMLElement, signal: AbortSignal) {
    const currentNode = () => state.nodes.get(stableId);
    if (element instanceof HTMLButtonElement || element instanceof HTMLAnchorElement) {
        element.addEventListener('click', event => {
            const node = currentNode();
            if (!node) return;
            if ((node.states & 1) !== 0) {
                event.preventDefault();
                return;
            }
            if (node.role === 6) event.preventDefault();
            if ((node.actions & 1) !== 0) {
                dispatchAccessibilityAction(state, stableId, state.tree.version, 1);
            }
        }, { signal });
    }
    element.addEventListener('focus', () => {
        const node = currentNode();
        if (!node || state.suppressFocusAction) return;
        if ((node.actions & 2) !== 0) {
            dispatchAccessibilityAction(state, stableId, state.tree.version, 2);
        }
    }, { signal });
    if (element instanceof HTMLInputElement) {
        element.addEventListener('input', () => {
            const node = currentNode();
            if (node && (node.actions & 4) !== 0) {
                dispatchAccessibilityAction(state, stableId, state.tree.version, 4, element.value);
            }
        }, { signal });
    }
    if (element instanceof HTMLTextAreaElement) {
        wireNativeTextInput(state, stableId, element, signal);
    }
}

function dispatchAccessibilityAction(
    state: AccessibilityState,
    stableId: string,
    treeVersion: string,
    action: number,
    value?: string)
{
    void resolveInterop().then(interop => {
        const node = state.nodes.get(stableId);
        if (!interop || accessibilityHosts.get(state.canvas.id) !== state ||
            state.tree.version !== treeVersion || !node || (node.states & 1) !== 0 ||
            (node.actions & action) === 0) return;
        const request: { treeVersion: string; stableId: string; action: number; value?: string } = {
            treeVersion,
            stableId,
            action
        };
        if (value !== undefined) request.value = value;
        try {
            interop.OnAccessibilityAction(JSON.stringify(request));
        } catch { }
    });
}

function dispatchTextEdit(state: AccessibilityState, stableId: string, textarea: HTMLTextAreaElement, kind: number) {
    const input = state.textInput;
    const treeVersion = state.tree.version;
    if (!input || input.stableId !== stableId) return;
    const payload = {
        treeVersion,
        stableId,
        text: textarea.value,
        selectionStart: textarea.selectionStart,
        selectionLength: textarea.selectionEnd - textarea.selectionStart,
        compositionText: input.compositionText,
        compositionStart: input.compositionStart,
        compositionLength: input.compositionLength,
        kind
    };
    void resolveInterop().then(interop => {
        if (!interop || accessibilityHosts.get(state.canvas.id) !== state ||
            state.tree.version !== treeVersion || state.textInput?.stableId !== stableId) return;
        try {
            const accepted = interop.OnAccessibilityTextEdit(JSON.stringify(payload));
            if (kind === 1 || kind === 2) settleComposition(state, stableId, accepted);
        } catch {
            if (kind === 1 || kind === 2) settleComposition(state, stableId, false);
        }
    });
}

function settleComposition(state: AccessibilityState, stableId: string, accepted: boolean) {
    if (!state.compositionPendingCommit) return;
    if (accepted) return;
    state.compositionPendingCommit = false;
    const textarea = state.elements.get(stableId);
    if (textarea instanceof HTMLTextAreaElement && state.textInput?.stableId === stableId) {
        applyTextInputSnapshot(state, textarea, state.textInput, false, true);
    }
}

function wireNativeTextInput(state: AccessibilityState, stableId: string, textarea: HTMLTextAreaElement, signal: AbortSignal) {
    textarea.addEventListener('compositionstart', () => {
        const input = state.textInput;
        if (!input || input.stableId !== stableId) return;
        state.composing = true;
        state.compositionPendingCommit = false;
        input.compositionStart = textarea.selectionStart;
        input.compositionText = '';
        input.compositionLength = 0;
    }, { signal });
    textarea.addEventListener('compositionupdate', event => {
        const input = state.textInput;
        if (!input || input.stableId !== stableId) return;
        input.compositionText = (event as CompositionEvent).data;
        input.compositionLength = input.compositionText.length;
        dispatchTextEdit(state, stableId, textarea, 0);
    }, { signal });
    textarea.addEventListener('input', () => dispatchTextEdit(state, stableId, textarea, 0), { signal });
    textarea.addEventListener('compositionend', event => {
        const input = state.textInput;
        if (!input || input.stableId !== stableId) return;
        const kind = (event as CompositionEvent).data ? 1 : 2;
        state.composing = false;
        state.compositionPendingCommit = true;
        input.compositionText = '';
        input.compositionLength = 0;
        dispatchTextEdit(state, stableId, textarea, kind);
    }, { signal });
    const selectionChanged = () => dispatchTextEdit(state, stableId, textarea, 3);
    textarea.addEventListener('select', selectionChanged, { signal });
    textarea.addEventListener('keyup', selectionChanged, { signal });
}

function renderAccessibilityTree(state: AccessibilityState, tree: AccessibilityTree) {
    const previousElements = state.elements;
    const previousListeners = state.nodeListeners;
    state.elements = new Map();
    state.nodes = new Map();
    state.nodeListeners = new Map();
    state.parentOrigins = new Map();
    state.tree = tree;
    const positionNode = (
        node: AccessibilityNode,
        parent: HTMLElement,
        index: number,
        parentOrigin: Pick<AccessibilityRect, 'x' | 'y'>) =>
    {
        const tag = accessibilityTag(node);
        let element = previousElements.get(node.stableId);
        let listeners = previousListeners.get(node.stableId);
        if (!element || element.tagName.toLowerCase() !== tag) {
            listeners?.abort();
            element?.remove();
            element = accessibilityElement(node);
            listeners = new AbortController();
            installAccessibilityNodeListeners(state, node.stableId, element, listeners.signal);
        }
        state.nodes.set(node.stableId, node);
        state.elements.set(node.stableId, element);
        state.nodeListeners.set(node.stableId, listeners!);
        state.parentOrigins.set(node.stableId, parentOrigin);
        updateAccessibilityNode(state, node, element);
        const rect = state.canvas.getBoundingClientRect();
        setAccessibilityBounds(
            element,
            node.bounds,
            parentOrigin,
            state.canvas.width > 0 ? rect.width / state.canvas.width : 1,
            state.canvas.height > 0 ? rect.height / state.canvas.height : 1);
        placeAccessibilityNode(parent, element, index);
        for (let childIndex = 0; childIndex < node.children.length; childIndex++) {
            const child = node.children[childIndex];
            if (child) positionNode(child, element, childIndex, { x: node.bounds.x, y: node.bounds.y });
        }
    };

    if (tree.root) positionNode(tree.root, state.treeRoot, 0, { x: 0, y: 0 });
    for (const [stableId, oldElement] of previousElements) {
        if (state.elements.get(stableId) !== oldElement) oldElement.remove();
    }
    for (const [stableId, oldListeners] of previousListeners) {
        if (state.nodeListeners.get(stableId) !== oldListeners) oldListeners.abort();
    }
    if (state.textInput) {
        const active = state.elements.get(state.textInput.stableId);
        if (active instanceof HTMLTextAreaElement) {
            applyTextInputSnapshot(
                state,
                active,
                state.textInput,
                false,
                !state.composing && !state.compositionPendingCommit);
        }
    }
    const focusedNode = findFocusedAccessibilityNode(tree.root);
    const focusedElement = focusedNode ? state.elements.get(focusedNode.stableId) : undefined;
    if (focusedElement && focusedElement !== document.activeElement) {
        state.suppressFocusAction = true;
        focusedElement.focus();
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

function positionAccessibilityTree(state: AccessibilityState) {
    const rect = state.canvas.getBoundingClientRect();
    const scaleX = state.canvas.width > 0 ? rect.width / state.canvas.width : 1;
    const scaleY = state.canvas.height > 0 ? rect.height / state.canvas.height : 1;
    for (const [stableId, node] of state.nodes) {
        const element = state.elements.get(stableId);
        if (!element) continue;
        const caretBounds = state.textInput?.stableId === stableId ? state.textInput.caretBounds : node.bounds;
        setAccessibilityBounds(
            element,
            caretBounds,
            state.parentOrigins.get(stableId) ?? { x: 0, y: 0 },
            scaleX,
            scaleY);
        if (state.textInput?.stableId === stableId) {
            element.style.height = `${Math.max(16, caretBounds.height * scaleY)}px`;
        }
    }
}

function applyTextInputSnapshot(
    state: AccessibilityState,
    textarea: HTMLTextAreaElement,
    input: AccessibilityTextInput,
    focus: boolean,
    writeDom: boolean)
{
    if (writeDom && !state.composing && !state.compositionPendingCommit) {
        textarea.value = input.text;
        const start = Math.max(0, Math.min(input.selectionStart, textarea.value.length));
        const end = Math.max(start, Math.min(start + input.selectionLength, textarea.value.length));
        textarea.setSelectionRange(start, end);
    }
    positionAccessibilityTree(state);
    if (focus && document.activeElement !== textarea) {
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
        elements: new Map(),
        nodes: new Map(),
        nodeListeners: new Map(),
        parentOrigins: new Map(),
        tree,
        textInput: null,
        composing: false,
        compositionPendingCommit: false,
        suppressFocusAction: false
    };
    accessibilityHosts.set(canvasElementId, state);
    positionAccessibilityHost(state);
    const updatePosition = () => {
        positionAccessibilityHost(state);
        positionAccessibilityTree(state);
    };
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
        state.composing = false;
        state.compositionPendingCommit = false;
        applyTextInputSnapshot(state, element, snapshot, true, true);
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
        const previous = state.textInput;
        if (state.compositionPendingCommit && snapshot.treeVersion !== previous.treeVersion) {
            state.compositionPendingCommit = false;
        }
        state.textInput = snapshot;
        applyTextInputSnapshot(
            state,
            element,
            snapshot,
            false,
            !state.composing && !state.compositionPendingCommit);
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
    state.composing = false;
    state.compositionPendingCommit = false;
    if (element instanceof HTMLTextAreaElement && document.activeElement === element) element.blur();
    positionAccessibilityTree(state);
}

export function detachAccessibility(canvasElementId: string) {
    const state = accessibilityHosts.get(canvasElementId);
    if (!state) return;
    state.listeners.abort();
    for (const listeners of state.nodeListeners.values()) listeners.abort();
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
        canvas.style.cursor = state?.cursor ?? 'default';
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

export function setPlatformCursor(canvasElementId: string, cursor: string) {
    const canvas = document.getElementById(canvasElementId);
    let state = armedCanvases.get(canvasElementId);
    if (!state && canvas instanceof HTMLCanvasElement) {
        attachPlatformCanvas(canvas, {});
        state = armedCanvases.get(canvasElementId);
    }

    if (!state || !(canvas instanceof HTMLCanvasElement)) return;
    const supportedCursors = new Set(['default', 'pointer', 'text', 'grab', 'grabbing', 'crosshair', 'wait', 'none']);
    state.cursor = supportedCursors.has(cursor) ? cursor : 'default';
    canvas.style.cursor = state.mode === 0 ? state.cursor : 'none';
}

export function currentPath() {
    return `${location.pathname}${location.search}${location.hash}`;
}

export function navigate(path: string, replace: boolean) {
    const target = new URL(path, location.href);
    if (target.origin !== location.origin) throw new Error('Navigation must stay within the application origin.');
    if (replace) history.replaceState(null, '', target);
    else history.pushState(null, '', target);
}

export function openExternalUrl(url: string) {
    const target = new URL(url);
    if (target.protocol !== 'http:' && target.protocol !== 'https:') {
        throw new Error('External URLs must use the http or https scheme.');
    }
    window.open(target.href, '_blank', 'noopener,noreferrer');
}

export async function readClipboardText() {
    if (!navigator.clipboard?.readText) throw new Error('Browser clipboard read access is unavailable.');
    return await navigator.clipboard.readText();
}

export async function writeClipboardText(text: string) {
    if (!navigator.clipboard?.writeText) throw new Error('Browser clipboard write access is unavailable.');
    await navigator.clipboard.writeText(text);
}
