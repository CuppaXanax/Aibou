import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { test } from "node:test";
import * as platform from "../../src/platforms/Aibou.Platform.Web/wwwroot/aibou-platform.js";

test("browser accessibility settings track DPI, text zoom, and media preferences", async () => {
    const queries = new Map();
    globalThis.matchMedia = (query) => {
        const media = {
            matches: query === "(prefers-reduced-motion: reduce)" || query === "(forced-colors: active)",
            addEventListener(_type, listener) {
                this.listener = listener;
            }
        };
        queries.set(query, media);
        return media;
    };

    const resizeListeners = [];
    globalThis.window = {
        devicePixelRatio: 2.5,
        addEventListener(type, listener) {
            if (type === "resize") resizeListeners.push(listener);
        }
    };
    globalThis.document = {
        documentElement: {},
        pointerLockElement: null,
        addEventListener() {},
        getElementById() { return null; }
    };
    let rootFontSize = "24px";
    globalThis.getComputedStyle = () => ({ fontSize: rootFontSize });

    const updates = [];
    const canvas = {
        id: "wave1-test",
        style: {},
        addEventListener() {}
    };
    platform.attachPlatformCanvas(canvas, {
        onAccessibilitySettingsChanged: (...settings) => updates.push(settings)
    });

    assert.deepEqual(updates.at(-1), [2.5, 1.5, true, true, 0]);

    queries.get("(prefers-reduced-motion: reduce)").matches = false;
    queries.get("(prefers-contrast: more)").matches = true;
    queries.get("(forced-colors: active)").matches = false;
    window.devicePixelRatio = 1.25;
    rootFontSize = "20px";
    queries.get("(prefers-reduced-motion: reduce)").listener();
    resizeListeners[0]();

    assert.deepEqual(updates.at(-1), [1.25, 1.25, false, true, 0]);
});

test("browser clipboard awaits success and preserves permission failures", async () => {
    const previousNavigator = Object.getOwnPropertyDescriptor(globalThis, "navigator");
    let text = "copied text";
    Object.defineProperty(globalThis, "navigator", {
        configurable: true,
        value: {
            clipboard: {
                async readText() { return text; },
                async writeText(value) { text = value; }
            }
        }
    });

    try {
        assert.equal(await platform.readClipboardText(), "copied text");
        await platform.writeClipboardText("updated text");
        assert.equal(text, "updated text");

        navigator.clipboard.readText = async () => { throw new Error("read permission denied"); };
        navigator.clipboard.writeText = async () => { throw new Error("write permission denied"); };
        await assert.rejects(platform.readClipboardText(), /read permission denied/);
        await assert.rejects(platform.writeClipboardText("blocked"), /write permission denied/);
    } finally {
        if (previousNavigator) {
            Object.defineProperty(globalThis, "navigator", previousNavigator);
        } else {
            delete globalThis.navigator;
        }
    }
});


test("production Web accessibility serializer fixture emits ARIA into the browser DOM", async () => {
    const names = [
        "document", "window", "HTMLCanvasElement", "HTMLButtonElement", "HTMLAnchorElement",
        "HTMLTextAreaElement", "HTMLInputElement", "ResizeObserver"
    ];
    const descriptors = new Map(names.map(name => [name, Object.getOwnPropertyDescriptor(globalThis, name)]));

    class FakeElement {
        constructor(tagName) {
            this.tagName = tagName.toUpperCase();
            this.children = [];
            this.attributes = new Map();
            this.listeners = new Map();
            this.dataset = {};
            this.style = {};
            this.tabIndex = -1;
            this.disabled = false;
            this.readOnly = false;
            this.required = false;
            this.value = "";
            this.selectionStart = 0;
            this.selectionEnd = 0;
            this.parentElement = null;
            this.textContent = "";
        }
        setAttribute(name, value) { this.attributes.set(name, String(value)); }
        getAttribute(name) { return this.attributes.get(name) ?? null; }
        removeAttribute(name) { this.attributes.delete(name); }
        addEventListener(type, listener) {
            const listeners = this.listeners.get(type) ?? [];
            listeners.push(listener);
            this.listeners.set(type, listeners);
        }
        dispatch(type, event = {}) {
            event.target ??= this;
            event.preventDefault ??= () => {};
            for (const listener of this.listeners.get(type) ?? []) listener(event);
        }
        append(...elements) {
            for (const element of elements) {
                element.parentElement = this;
                this.children.push(element);
            }
        }
        insertBefore(element, reference) {
            if (element.parentElement) {
                const prior = element.parentElement.children.indexOf(element);
                if (prior >= 0) element.parentElement.children.splice(prior, 1);
            }
            const index = reference ? this.children.indexOf(reference) : -1;
            if (index < 0) this.children.push(element);
            else this.children.splice(index, 0, element);
            element.parentElement = this;
            return element;
        }
        remove() {
            if (!this.parentElement) return;
            const index = this.parentElement.children.indexOf(this);
            if (index >= 0) this.parentElement.children.splice(index, 1);
            this.parentElement = null;
        }
        focus() {
            dom.activeElement = this;
            this.dispatch("focus");
        }
        blur() { if (dom.activeElement === this) dom.activeElement = null; }
        setSelectionRange(start, end) { this.selectionStart = start; this.selectionEnd = end; }
    }
    class FakeCanvas extends FakeElement {
        constructor(id) { super("canvas"); this.id = id; this.width = 160; this.height = 64; }
        getBoundingClientRect() { return { left: 10, top: 20, width: 320, height: 128 }; }
    }
    class FakeButton extends FakeElement {}
    class FakeAnchor extends FakeElement {}
    class FakeTextArea extends FakeElement {}
    class FakeInput extends FakeElement {}

    const canvas = new FakeCanvas("wave5-dom");
    const dom = {
        activeElement: null,
        pointerLockElement: null,
        body: new FakeElement("body"),
        documentElement: new FakeElement("html"),
        getElementById(id) { return id === canvas.id ? canvas : null; },
        createElement(tag) {
            if (tag === "canvas") return new FakeCanvas("");
            if (tag === "button") return new FakeButton(tag);
            if (tag === "a") return new FakeAnchor(tag);
            if (tag === "textarea") return new FakeTextArea(tag);
            if (tag === "input") return new FakeInput(tag);
            return new FakeElement(tag);
        },
        addEventListener() {}
    };
    const win = { addEventListener() {} };
    const globals = {
        document: dom,
        window: win,
        HTMLCanvasElement: FakeCanvas,
        HTMLButtonElement: FakeButton,
        HTMLAnchorElement: FakeAnchor,
        HTMLTextAreaElement: FakeTextArea,
        HTMLInputElement: FakeInput,
        ResizeObserver: undefined
    };
    for (const [name, value] of Object.entries(globals)) {
        Object.defineProperty(globalThis, name, { configurable: true, writable: true, value });
    }

    try {
        const fixturePath = fileURLToPath(new URL("./Fixtures/platform-accessibility-tree.json", import.meta.url));
        const serializedTree = readFileSync(fixturePath, "utf8").trim();
        assert.equal(platform.attachAccessibility(canvas.id, serializedTree), true);

        const host = dom.body.children[0];
        const [treeRoot, liveRegion] = host.children;
        const [rootNode] = treeRoot.children;
        const [button, textbox, status] = rootNode.children;
        assert.equal(button.tagName, "BUTTON");
        assert.equal(button.getAttribute("role"), "button");
        assert.equal(button.getAttribute("aria-label"), "Start");
        assert.equal(button.getAttribute("aria-pressed"), null);
        assert.equal(textbox.tagName, "TEXTAREA");
        assert.equal(textbox.getAttribute("dir"), "rtl");
        assert.equal(textbox.getAttribute("aria-required"), "true");
        assert.equal(textbox.value, "A");
        assert.equal(status.getAttribute("aria-live"), "polite");
        assert.equal(status.getAttribute("aria-busy"), "true");
        assert.equal(dom.activeElement, button);

        let prevented = false;
        treeRoot.dispatch("keydown", { key: "ArrowDown", preventDefault() { prevented = true; } });
        assert.equal(prevented, true);
        assert.equal(dom.activeElement, textbox);

        assert.equal(await platform.announceAccessibility(canvas.id, JSON.stringify({ text: "Saved", politeness: 2 })), true);
        await Promise.resolve();
        assert.equal(liveRegion.getAttribute("aria-live"), "assertive");
        assert.equal(liveRegion.textContent, "Saved");

        const updatedTree = JSON.parse(serializedTree);
        updatedTree.root.children[2].states = 0;
        assert.equal(platform.updateAccessibilityTree(canvas.id, JSON.stringify(updatedTree)), true);
        assert.equal(status.getAttribute("aria-busy"), null);
        assert.equal(status.textContent, "Ready");
        platform.detachAccessibility(canvas.id);
        assert.equal(dom.body.children.length, 0);
    } finally {
        platform.detachAccessibility("wave5-dom");
        for (const [name, descriptor] of descriptors) {
            if (descriptor) Object.defineProperty(globalThis, name, descriptor);
            else delete globalThis[name];
        }
    }
});
