import assert from 'node:assert/strict';
import test from 'node:test';
import { attachPlatformCanvas, detach } from '../../src/platforms/Aibou.Platform.Web/wwwroot/aibou-platform.js';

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
