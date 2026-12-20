import assert from 'node:assert/strict';
import test from 'node:test';
import { attachPlatformCanvas, detach, fetchCachedBundle } from '../../src/platforms/Aibou.Platform.Web/wwwroot/aibou-platform.js';

test('a stalled bundle download reports a timeout to the original request', async t => {
    const failures = [];
    const interop = { OnBundleFetchFailed: (...args) => failures.push(args) };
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
