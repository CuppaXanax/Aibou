import assert from "node:assert/strict";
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
