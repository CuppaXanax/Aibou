import assert from 'node:assert/strict';
import test from 'node:test';
import {
    announceAccessibility,
    attachAccessibility,
    attachPlatformCanvas,
    beginAccessibilityTextInput,
    detach,
    detachAccessibility,
    endAccessibilityTextInput,
    fetchCachedBundle,
    updateAccessibilityTextInput,
    updateAccessibilityTree
} from '../../src/platforms/Aibou.Platform.Web/wwwroot/aibou-platform.js';

test('a stalled bundle download reports a timeout to the original request', async t => {
    const failures = [];
    const interop = {
        OnBundleFetchFailed: (...args) => failures.push(args),
        OnAccessibilityAction: json => (globalThis.__accessibilityActions ??= []).push(JSON.parse(json)),
        OnAccessibilityTextEdit: json => (globalThis.__accessibilityTextEdits ??= []).push(JSON.parse(json))
    };
    globalThis.getDotnetRuntime = () => ({
        getAssemblyExports: async () => ({ Aibou: { Platform: { Web: { WebPlatformInterop: interop } } } })
    });
    globalThis.caches = { open: async () => ({ match: async () => undefined }) };
    t.after(() => { delete globalThis.caches; delete globalThis.getDotnetRuntime; });
    t.mock.method(globalThis, 'fetch', async (_, options) => {
        const signal = options?.signal;
        if (!signal) throw new Error('missing deadline');
        await new Promise((_, reject) => {
            const guard = setTimeout(() => reject(new Error('deadline ignored')), 500);
            signal.addEventListener('abort', () => { clearTimeout(guard); reject(signal.reason); });
        });
    });
    await fetchCachedBundle('https://example.invalid/game', 'unused', 17, 5);
    assert.equal(failures.length, 1);
    assert.equal(failures[0][0], 17);
    assert.match(failures[0][1], /timed out|timeout/i);
});

test('a retired canvas receives no input when its ID is reused', () => {
    globalThis.document = new EventTarget();
    globalThis.window = new EventTarget();
    const first = Object.assign(new EventTarget(), { id: 'game' });
    const second = Object.assign(new EventTarget(), { id: 'game' });
    const events = [];
    attachPlatformCanvas(first, {
        onFocusChanged: () => events.push('old focus'),
        onPointerMove: () => events.push('old move')
    });
    window.dispatchEvent(new Event('focus'));
    detach('game');
    attachPlatformCanvas(second, {
        onFocusChanged: () => events.push('new focus'),
        onPointerMove: () => events.push('new move')
    });
    window.dispatchEvent(new Event('focus'));
    first.dispatchEvent(new Event('pointermove'));
    second.dispatchEvent(new Event('pointermove'));
    detach('game');
    assert.deepEqual(events, ['old focus', 'new focus', 'new move']);
});

test('canvas-aligned accessibility DOM exposes semantics, routes actions and native text edits', async t => {
    class FakeElement extends EventTarget {
        constructor(tagName) {
            super();
            this.tagName = tagName;
            this.style = {};
            this.dataset = {};
            this.attributes = new Map();
            this.children = [];
            this.parentElement = null;
            this.id = '';
            this.textContent = '';
            this.value = '';
            this.tabIndex = -1;
            this.disabled = false;
            this.readOnly = false;
            this.required = false;
            this.selectionStart = 0;
            this.selectionEnd = 0;
        }
        append(...children) {
            for (const child of children) {
                child.parentElement = this;
                this.children.push(child);
            }
        }
        replaceChildren(...children) {
            this.children = [];
            this.append(...children);
        }
        setAttribute(name, value) { this.attributes.set(name, String(value)); }
        getAttribute(name) { return this.attributes.get(name) ?? null; }
        removeAttribute(name) { this.attributes.delete(name); }
        focus() {
            globalThis.document.activeElement = this;
            this.dispatchEvent(new Event('focus'));
        }
        blur() {
            if (globalThis.document.activeElement === this) globalThis.document.activeElement = globalThis.document.body;
        }
        setSelectionRange(start, end) {
            this.selectionStart = start;
            this.selectionEnd = end;
        }
        remove() {
            if (!this.parentElement) return;
            this.parentElement.children = this.parentElement.children.filter(child => child !== this);
            this.parentElement = null;
        }
    }
    class FakeCanvas extends FakeElement {
        constructor(id) {
            super('canvas');
            this.id = id;
            this.width = 640;
            this.height = 360;
        }
        getBoundingClientRect() { return { left: 20, top: 30, width: 320, height: 180 }; }
    }
    class FakeTextarea extends FakeElement {}
    class FakeInput extends FakeElement {}
    const body = new FakeElement('body');
    const canvas = new FakeCanvas('a11y-game');
    body.append(canvas);
    globalThis.document = Object.assign(new EventTarget(), {
        body,
        activeElement: body,
        createElement(tagName) {
            if (tagName === 'textarea') return new FakeTextarea(tagName);
            if (tagName === 'input') return new FakeInput(tagName);
            return new FakeElement(tagName);
        },
        getElementById(id) {
            const visit = element => element.id === id ? element : element.children.map(visit).find(Boolean);
            return visit(body) ?? null;
        }
    });
    globalThis.HTMLCanvasElement = FakeCanvas;
    globalThis.HTMLTextAreaElement = FakeTextarea;
    globalThis.HTMLInputElement = FakeInput;
    globalThis.window = new EventTarget();
    globalThis.__accessibilityActions = [];
    globalThis.__accessibilityTextEdits = [];
    t.after(() => {
        detachAccessibility(canvas.id);
        delete globalThis.document;
        delete globalThis.HTMLCanvasElement;
        delete globalThis.HTMLTextAreaElement;
        delete globalThis.HTMLInputElement;
        delete globalThis.window;
        delete globalThis.__accessibilityActions;
        delete globalThis.__accessibilityTextEdits;
    });

    const textboxId = 'c1744102-d842-4f94-9cf0-e7415fb0a012';
    const buttonId = 'c1744102-d842-4f94-9cf0-e7415fb0a013';
    const sliderId = 'c1744102-d842-4f94-9cf0-e7415fb0a014';
    const tree = {
        version: '42',
        root: {
            stableId: 'c1744102-d842-4f94-9cf0-e7415fb0a011', id: 'root', role: 1, label: 'Game', value: '',
            states: 0, actions: 0, bounds: { x: 0, y: 0, width: 640, height: 360 },
            headingLevel: 0, politeness: 0, flowDirection: 2,
            children: [
                { stableId: 'c1744102-d842-4f94-9cf0-e7415fb0a015', id: 'heading', role: 5, label: 'Inventory', value: 'Inventory',
                    states: 0, actions: 0, bounds: { x: 10, y: 12, width: 100, height: 24 }, headingLevel: 2, politeness: 0, flowDirection: 0, children: [] },
                { stableId: buttonId, id: 'save', role: 3, label: 'Save', value: '',
                    states: 8 | 16 | 32 | 64 | 256 | 512 | 1024 | 2048, actions: 3, bounds: { x: 20, y: 40, width: 100, height: 32 }, headingLevel: 0, politeness: 0, flowDirection: 0, children: [] },
                { stableId: sliderId, id: 'volume', role: 4, label: 'Volume', value: '0.5',
                    states: 0, actions: 6, bounds: { x: 20, y: 80, width: 100, height: 20 }, headingLevel: 0, politeness: 0, flowDirection: 0, children: [] },
                { stableId: textboxId, id: 'name', role: 8, label: 'Player name', value: 'A😀B',
                    states: 0, actions: 6, bounds: { x: 20, y: 110, width: 200, height: 30 }, headingLevel: 0, politeness: 0, flowDirection: 0, children: [] },
                { stableId: 'c1744102-d842-4f94-9cf0-e7415fb0a016', id: 'status', role: 7, label: 'Status', value: 'Ready',
                    states: 0, actions: 0, bounds: { x: 20, y: 150, width: 100, height: 20 }, headingLevel: 0, politeness: 1, flowDirection: 0, children: [] },
                { stableId: 'c1744102-d842-4f94-9cf0-e7415fb0a017', id: 'description', role: 2, label: 'Description', value: 'Text',
                    states: 0, actions: 0, bounds: { x: 20, y: 180, width: 100, height: 20 }, headingLevel: 0, politeness: 0, flowDirection: 0, children: [] },
                { stableId: 'c1744102-d842-4f94-9cf0-e7415fb0a018', id: 'help', role: 6, label: 'Help', value: '',
                    states: 0, actions: 3, bounds: { x: 20, y: 210, width: 100, height: 20 }, headingLevel: 0, politeness: 0, flowDirection: 0, children: [] },
                { stableId: 'c1744102-d842-4f94-9cf0-e7415fb0a019', id: 'readonly', role: 8, label: 'Read only', value: 'Locked',
                    states: 256, actions: 2, bounds: { x: 20, y: 240, width: 100, height: 20 }, headingLevel: 0, politeness: 0, flowDirection: 0, children: [] }
            ]
        }
    };
    assert.equal(attachAccessibility(canvas.id, JSON.stringify(tree)), true);
    const host = document.getElementById(`${canvas.id}-aibou-accessibility`);
    assert.equal(host.style.left, '20px');
    assert.equal(host.style.top, '30px');
    assert.equal(host.style.width, '320px');
    assert.equal(host.style.pointerEvents, 'none');
    const findNode = stableId => {
        const visit = element => element.dataset.aibouStableId === stableId
            ? element
            : element.children.map(visit).find(Boolean);
        return visit(host);
    };
    const heading = findNode(tree.root.children[0].stableId);
    const button = findNode(buttonId);
    const slider = findNode(sliderId);
    const textarea = findNode(textboxId);
    assert.equal(heading.tagName, 'h2');
    assert.equal(heading.getAttribute('aria-level'), '2');
    assert.equal(heading.style.left, '5px');
    assert.equal(button.getAttribute('aria-pressed'), 'true');
    assert.equal(button.getAttribute('aria-selected'), 'true');
    assert.equal(button.getAttribute('aria-checked'), 'true');
    assert.equal(button.getAttribute('aria-expanded'), 'true');
    assert.equal(button.getAttribute('aria-readonly'), 'true');
    assert.equal(button.getAttribute('aria-required'), 'true');
    assert.equal(button.getAttribute('aria-invalid'), 'true');
    assert.equal(button.getAttribute('aria-busy'), 'true');
    assert.equal(button.style.pointerEvents, 'none');
    assert.equal(button.getAttribute('dir'), null);
    assert.equal(findNode('c1744102-d842-4f94-9cf0-e7415fb0a018').tagName, 'a');
    assert.equal(findNode('c1744102-d842-4f94-9cf0-e7415fb0a017').textContent, 'Text');
    assert.equal(host.children[0].children[0].getAttribute('dir'), 'rtl');

    button.dispatchEvent(new Event('click', { cancelable: true }));
    button.focus();
    slider.value = '0.75';
    slider.dispatchEvent(new Event('input'));
    await new Promise(resolve => setTimeout(resolve, 0));
    assert.deepEqual(globalThis.__accessibilityActions.map(action => action.action), [1, 2, 4]);
    assert.equal(globalThis.__accessibilityActions[0].treeVersion, '42');
    assert.equal(globalThis.__accessibilityActions[2].value, '0.75');

    const navigation = new Event('keydown', { cancelable: true });
    Object.defineProperty(navigation, 'key', { value: 'ArrowDown' });
    host.children[0].dispatchEvent(navigation);
    assert.equal(navigation.defaultPrevented, true);

    const inputSnapshot = {
        treeVersion: '42', stableId: textboxId, text: 'A😀B', selectionStart: 3, selectionLength: 0,
        compositionText: '', compositionStart: 0, compositionLength: 0,
        caretBounds: { x: 40, y: 110, width: 1, height: 18 }
    };
    assert.equal(beginAccessibilityTextInput(canvas.id, JSON.stringify({ ...inputSnapshot, stableId: buttonId })), false);
    assert.equal(beginAccessibilityTextInput(canvas.id, JSON.stringify({ ...inputSnapshot, stableId: 'c1744102-d842-4f94-9cf0-e7415fb0a019' })), false);
    assert.equal(beginAccessibilityTextInput(canvas.id, JSON.stringify({ ...inputSnapshot, treeVersion: '41' })), false);
    assert.equal(beginAccessibilityTextInput(canvas.id, JSON.stringify(inputSnapshot)), true);
    assert.equal(document.activeElement, textarea);
    assert.equal(textarea.value, 'A😀B');
    assert.equal(textarea.selectionStart, 3);
    assert.equal(textarea.style.left, '20px');
    const paste = new Event('paste', { cancelable: true });
    textarea.dispatchEvent(paste);
    assert.equal(paste.defaultPrevented, false);

    textarea.dispatchEvent(new Event('compositionstart'));
    const composition = new Event('compositionupdate');
    Object.defineProperty(composition, 'data', { value: '😀' });
    textarea.dispatchEvent(composition);
    textarea.value = 'A😀😀B';
    textarea.setSelectionRange(5, 5);
    textarea.dispatchEvent(new Event('input'));
    const compositionEnd = new Event('compositionend');
    Object.defineProperty(compositionEnd, 'data', { value: '😀' });
    textarea.dispatchEvent(compositionEnd);
    textarea.setSelectionRange(1, 3);
    textarea.dispatchEvent(new Event('select'));
    textarea.dispatchEvent(new Event('compositionstart'));
    textarea.dispatchEvent(new Event('compositionend'));
    await new Promise(resolve => setTimeout(resolve, 0));
    assert.equal(globalThis.__accessibilityTextEdits[0].kind, 0);
    assert.equal(globalThis.__accessibilityTextEdits[0].compositionText, '😀');
    assert.equal(globalThis.__accessibilityTextEdits[0].compositionLength, 2);
    assert.equal(globalThis.__accessibilityTextEdits[1].text, 'A😀😀B');
    assert.equal(globalThis.__accessibilityTextEdits[2].kind, 1);
    assert.equal(globalThis.__accessibilityTextEdits[3].kind, 3);
    assert.equal(globalThis.__accessibilityTextEdits[3].selectionLength, 2);
    assert.equal(globalThis.__accessibilityTextEdits[4].kind, 2);

    const updated = structuredClone(tree);
    updated.version = '43';
    updated.root.children[1].label = 'Saved';
    assert.equal(updateAccessibilityTree(canvas.id, JSON.stringify(updated)), true);
    assert.equal(updateAccessibilityTree(canvas.id, '{'), false);
    assert.equal(updateAccessibilityTextInput(canvas.id, JSON.stringify({ ...inputSnapshot, stableId: buttonId })), false);
    assert.equal(updateAccessibilityTextInput(canvas.id, JSON.stringify({ ...inputSnapshot, treeVersion: '43', text: 'Changed' })), true);
    assert.equal(announceAccessibility(canvas.id, JSON.stringify({ text: 'Saved', politeness: 2 })), true);
    await Promise.resolve();
    assert.equal(host.children[1].textContent, 'Saved');
    assert.equal(host.children[1].getAttribute('aria-live'), 'assertive');
    endAccessibilityTextInput(canvas.id, textboxId);
    assert.equal(textarea.readOnly, false);
    const invalidTree = structuredClone(updated);
    invalidTree.root.children = null;
    assert.equal(updateAccessibilityTree(canvas.id, JSON.stringify(invalidTree)), false);
    detach(canvas.id);
    assert.equal(document.getElementById(`${canvas.id}-aibou-accessibility`), null);
    assert.equal(updateAccessibilityTree(canvas.id, JSON.stringify(updated)), false);
    assert.equal(announceAccessibility(canvas.id, JSON.stringify({ text: 'unavailable', politeness: 1 })), false);
    assert.equal(beginAccessibilityTextInput(canvas.id, JSON.stringify(inputSnapshot)), false);
    assert.equal(attachAccessibility(canvas.id, '{'), false);
    const malformedTree = structuredClone(tree);
    malformedTree.version = '44';
    malformedTree.root.children = null;
    assert.equal(attachAccessibility(canvas.id, JSON.stringify(malformedTree)), false);
    assert.equal(document.getElementById(`${canvas.id}-aibou-accessibility`), null);
    assert.equal(attachAccessibility(canvas.id, JSON.stringify(tree)), true);
    detachAccessibility(canvas.id);
});
