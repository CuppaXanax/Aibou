import { chromium } from 'playwright-core';
import { resolve, sep, extname } from 'node:path';
import { stat, writeFile } from 'node:fs/promises';

const root = resolve(process.argv[2]);
const browser = await chromium.launch({
    channel: process.env.AIBOU_BROWSER || 'msedge'
});
try {
    const page = await browser.newPage();
    const capture = process.argv.includes('--capture');
    let archiveRequested = false;
    if (capture) await page.addInitScript(() => { globalThis.aibouCapture = true; });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    page.on('console', message => {
        if (message.type() === 'error') errors.push(message.text());
    });
    // Serve only the exported tree, embedded under a non-root path without isolation headers.
    await page.route('**/*', async route => {
        const url = new URL(route.request().url());
        if (url.href === 'https://host.test/') {
            return route.fulfill({ contentType: 'text/html', body:
                '<iframe width="800" height="450" src="https://game.test/upload/index.html"></iframe>' });
        }
        if (url.origin !== 'https://game.test' || !url.pathname.startsWith('/upload/'))
            return route.abort();
        const path = resolve(root, decodeURIComponent(url.pathname.slice('/upload/'.length)));
        if (path === resolve(root, 'shaders.bin')) archiveRequested = true;
        if (!path.startsWith(root + sep) || !(await stat(path).catch(() => null))?.isFile())
            return route.fulfill({ status: 404 });
        const contentType = { '.wasm': 'application/wasm', '.js': 'text/javascript' }[extname(path)];
        return route.fulfill({ path, contentType });
    });
    await page.goto('https://host.test/');
    const game = page.frameLocator('iframe');
    await game.locator('#status').filter({ hasNotText: 'Loading' })
        .waitFor({ state: 'attached', timeout: 60000 });
    const startup = await game.locator('#status').textContent();
    if (startup) throw new Error(startup);
    const canvas = game.locator('canvas');
    await canvas.click();
    await page.keyboard.press('Space');
    await page.locator('iframe').evaluate(frame => { frame.width = '640'; });
    await canvas.evaluate(() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => done()))));
    const status = await game.locator('#status').textContent();
    if (status || errors.length) throw new Error([status, ...errors].join('\n'));
    if (capture) {
        const archive = await canvas.evaluate(() => globalThis.exportShaders());
        await writeFile(resolve(root, 'shaders.bin'), Uint8Array.from(archive));
    } else if (!archiveRequested) throw new Error('Packaged game did not request shaders.bin.');
    console.log('Browser smoke passed: embedded startup, input and resize.');
} finally {
    await browser.close();
}
