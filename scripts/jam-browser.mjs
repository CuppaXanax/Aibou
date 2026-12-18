import { chromium } from 'playwright-core';
import { resolve, sep, extname, dirname } from 'node:path';
import { mkdir, stat, writeFile } from 'node:fs/promises';

const root = resolve(process.argv[2]);
const browser = await chromium.launch({
    channel: process.env.AIBOU_BROWSER || 'msedge',
    args: ['--enable-unsafe-webgpu', '--enable-unsafe-swiftshader']
});
async function verify() {
    const page = await browser.newPage();
    const captureIndex = process.argv.indexOf('--capture-shaders');
    const capture = process.argv.includes('--capture') || captureIndex >= 0;
    const capturePath = captureIndex >= 0 &&
        captureIndex + 1 < process.argv.length &&
        !process.argv[captureIndex + 1].startsWith('--')
        ? resolve(root, process.argv[captureIndex + 1])
        : resolve(root, 'shaders.bin');
    const reportDir = process.env.AIBOU_STARTER_REPORT;
    if (reportDir) await page.addInitScript(() => performance.setResourceTimingBufferSize(4096));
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
    if (process.argv.includes('--production')) {
        const colors = await canvas.evaluate(element => new Set(element.getContext('2d').getImageData(0, 0, 96, 64).data).size);
        if (colors < 6 || errors.length) throw new Error(`Browser raster failed: ${errors.join('; ')}`);
        console.log('Browser production smoke passed: vector raster, seek and unsupported process codec and UDP capture.');
        return;
    }
    await canvas.click();
    await page.keyboard.down('Space');
    await canvas.evaluate(() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => done()))));
    await page.keyboard.up('Space');
    await page.locator('iframe').evaluate(frame => { frame.width = '640'; });
    await canvas.evaluate(() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => done()))));
    const status = await game.locator('#status').textContent();
    if (status || errors.length) throw new Error([status, ...errors].join('\n'));
    if (reportDir) {
        const timing = await canvas.evaluate(canvas => {
            const mark = name => performance.getEntriesByName(`aibou.${name}`, 'mark')[0].startTime;
            const resources = performance.getEntriesByType('resource').filter(r => r.startTime < mark('first-frame'));
            // Resource downloads overlap one another and runtime startup. Count their union, not their sum.
            let downloadMs = 0, end = 0, encodedBytes = 0;
            for (const r of resources.sort((a, b) => a.startTime - b.startTime)) {
                downloadMs += Math.max(0, r.responseEnd - Math.max(end, r.startTime));
                end = Math.max(end, r.responseEnd);
                encodedBytes += r.encodedBodySize;
            }
            return {
                resources: resources.length, encodedBytes, downloadMs,
                gpuReadyMs: mark('gpu') - mark('boot'),
                runtimeMs: mark('runtime') - mark('gpu'),
                exportsAndAssetsMs: mark('assets') - mark('runtime'),
                initializeMs: mark('initialized') - mark('assets'),
                firstFrameMs: mark('first-frame'),
                firstInputFrameMs: mark('input-frame'),
                width: canvas.width, height: canvas.height
            };
        });
        if (!timing.resources || timing.width !== 640 || timing.height !== 450)
            throw new Error(`Unexpected starter timing or resize: ${JSON.stringify(timing)}`);
        const screenshot = await canvas.screenshot();
        await mkdir(reportDir, { recursive: true });
        await writeFile(resolve(reportDir, 'starter.png'), screenshot);
        await writeFile(resolve(reportDir, 'cold-start.json'), JSON.stringify(timing, null, 2));
        const pixels = await page.evaluate(async base64 => {
            const blob = new Blob([Uint8Array.from(atob(base64), c => c.charCodeAt(0))], { type: 'image/png' });
            const image = await createImageBitmap(blob);
            const ctx = new OffscreenCanvas(image.width, image.height).getContext('2d');
            ctx.drawImage(image, 0, 0);
            const rgb = (x, y) => Array.from(ctx.getImageData(x, y, 1, 1).data.slice(0, 3));
            // At 640 x 450 the 320 x 180 stage is centered at 2x scale.
            return [rgb(4, 4), rgb(298, 313), rgb(342, 313)];
        }, screenshot.toString('base64'));
        if (pixels[0].some((v, i) => Math.abs(v - [100, 149, 237][i]) > 2) ||
            !pixels.slice(1).some(rgb => rgb.every(v => v >= 250)))
            throw new Error(`Unexpected starter pixels: ${JSON.stringify(pixels)}`);
    }
    if (capture) {
        const archive = await canvas.evaluate(() => globalThis.exportShaders());
        await mkdir(dirname(capturePath), { recursive: true });
        await writeFile(capturePath, Uint8Array.from(archive));
    } else if (!archiveRequested) throw new Error('Packaged game did not request shaders.bin.');
    console.log('Browser smoke passed: embedded startup, input and resize.');
}
try {
    await verify();
} finally {
    await browser.close();
}
