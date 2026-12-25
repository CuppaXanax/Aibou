import { createServer } from 'node:http';
import { createReadStream, existsSync, statSync } from 'node:fs';
import { resolve, extname, sep, basename } from 'node:path';
import { inflateSync } from 'node:zlib';
import { pathToFileURL } from 'node:url';

const publishRoot = resolve(process.argv[2] ?? '');
const resultPath = resolve(process.argv[3] ?? '');
const fixtureRoot = resolve(process.argv[4] ?? '');
const cookMilliseconds = Number(process.argv[5]);
const mode = process.argv[6] ?? 'ui';
if (mode !== 'ui' && mode !== 'standard') {
    throw new Error(`Unknown browser replay mode: ${mode}`);
}
if (!Number.isFinite(cookMilliseconds) || cookMilliseconds < 0) {
    throw new Error(`Invalid direct-cook duration: ${process.argv[5]}`);
}
if (!existsSync(resolve(fixtureRoot, 'node_modules', 'playwright', 'index.mjs'))) {
    throw new Error(`Playwright is not installed under the external fixture root: ${fixtureRoot}`);
}
if (!existsSync(resolve(publishRoot, 'wwwroot', 'index.html'))) {
    throw new Error(`No published browser fixture at ${publishRoot}`);
}

const { chromium } = await import(pathToFileURL(resolve(fixtureRoot, 'node_modules', 'playwright', 'index.mjs')));
const mimeTypes = new Map([
    ['.css', 'text/css; charset=utf-8'],
    ['.html', 'text/html; charset=utf-8'],
    ['.js', 'text/javascript; charset=utf-8'],
    ['.json', 'application/json'],
    ['.svg', 'image/svg+xml'],
    ['.wasm', 'application/wasm'],
    ['.webmanifest', 'application/manifest+json'],
]);

function serve(pathname, acceptEncoding, response) {
    let relative = decodeURIComponent(pathname === '/' ? '/index.html' : pathname);
    if (relative.includes('\0') || relative.split('/').some(part => part === '..')) {
        response.writeHead(400).end();
        return;
    }

    relative = relative.replaceAll('/', sep);
    const uncompressed = resolve(publishRoot, 'wwwroot', `.${relative}`);
    const compressed = acceptEncoding.includes('br') ? `${uncompressed}.br` : `${uncompressed}.gz`;
    let filePath = uncompressed;
    if (existsSync(compressed) && acceptEncoding.includes(compressed.endsWith('.br') ? 'br' : 'gzip')) {
        filePath = compressed;
        response.setHeader('Content-Encoding', compressed.endsWith('.br') ? 'br' : 'gzip');
        response.setHeader('Vary', 'Accept-Encoding');
    }
    if (!filePath.startsWith(resolve(publishRoot, 'wwwroot') + sep) || !existsSync(filePath) || !statSync(filePath).isFile()) {
        response.writeHead(404).end(`Missing ${pathname}`);
        return;
    }

    const originalPath = filePath.replace(/\.(br|gz)$/, '');
    response.setHeader('Content-Type', mimeTypes.get(extname(originalPath)) ?? 'application/octet-stream');
    response.setHeader('Cache-Control', 'no-store');
    response.writeHead(200);
    createReadStream(filePath).pipe(response);
}

function pngPixels(png) {
    let offset = 8;
    let width = 0;
    let height = 0;
    let bitDepth = 0;
    let colorType = 0;
    const compressed = [];
    while (offset < png.length) {
        const length = png.readUInt32BE(offset);
        const type = png.toString('ascii', offset + 4, offset + 8);
        const data = png.subarray(offset + 8, offset + 8 + length);
        if (type === 'IHDR') {
            width = data.readUInt32BE(0);
            height = data.readUInt32BE(4);
            bitDepth = data[8];
            colorType = data[9];
        } else if (type === 'IDAT') {
            compressed.push(data);
        } else if (type === 'IEND') {
            break;
        }
        offset += length + 12;
    }

    const bytesPerPixel = colorType === 6 ? 4 : colorType === 2 ? 3 : 0;
    if (bitDepth !== 8 || bytesPerPixel === 0) {
        throw new Error(`Unexpected screenshot PNG format: bit depth ${bitDepth}, color type ${colorType}.`);
    }
    const scanlines = inflateSync(Buffer.concat(compressed));
    const stride = width * bytesPerPixel;
    const pixels = Buffer.alloc(height * stride);
    let inputOffset = 0;
    for (let y = 0; y < height; y++) {
        const filter = scanlines[inputOffset++];
        const lineOffset = y * stride;
        for (let x = 0; x < stride; x++) {
            const raw = scanlines[inputOffset++];
            const left = x >= bytesPerPixel ? pixels[lineOffset + x - bytesPerPixel] : 0;
            const up = y > 0 ? pixels[lineOffset + x - stride] : 0;
            const upperLeft = y > 0 && x >= bytesPerPixel ? pixels[lineOffset + x - stride - bytesPerPixel] : 0;
            let predictor = 0;
            if (filter === 1) predictor = left;
            if (filter === 2) predictor = up;
            if (filter === 3) predictor = Math.floor((left + up) / 2);
            if (filter === 4) {
                const p = left + up - upperLeft;
                const pa = Math.abs(p - left);
                const pb = Math.abs(p - up);
                const pc = Math.abs(p - upperLeft);
                predictor = pa <= pb && pa <= pc ? left : pb <= pc ? up : upperLeft;
            }
            if (filter > 4) throw new Error(`Unknown PNG row filter ${filter}.`);
            pixels[lineOffset + x] = (raw + predictor) & 0xff;
        }
    }
    return { width, height, bytesPerPixel, pixels };
}

const server = createServer((request, response) => {
    const url = new URL(request.url ?? '/', 'http://127.0.0.1');
    serve(url.pathname, request.headers['accept-encoding'] ?? '', response);
});
await new Promise(resolveListen => server.listen(0, '127.0.0.1', resolveListen));
const address = server.address();
const profile = resolve(fixtureRoot, `.browser-profile-${basename(publishRoot)}`);
let browser;
try {
    browser = await chromium.launchPersistentContext(profile, {
        channel: 'msedge',
        headless: process.env.AIBOU_BROWSER_HEADLESS !== 'false',
        viewport: mode === 'standard' ? { width: 128, height: 128 } : { width: 160, height: 120 },
    });
    const page = await browser.newPage();
    await page.addInitScript(() => {
        if (!navigator.gpu) throw new Error('WebGPU is unavailable in this browser.');
        const request = navigator.gpu.requestAdapter.bind(navigator.gpu);
        navigator.gpu.requestAdapter = async options => {
            const adapter = await request(options);
            if (adapter) {
                const info = adapter.info ?? await adapter.requestAdapterInfo();
                window.aibouAdapter = {
                    vendor: info.vendor, architecture: info.architecture,
                    device: info.device, description: info.description,
                    fallback: info.isFallbackAdapter ?? adapter.isFallbackAdapter,
                };
            }
            return adapter;
        };
    });
    const pageErrors = [];
    page.on('pageerror', error => pageErrors.push(error.message));
    page.on('console', message => {
        if (message.type() === 'error') console.error(message.text());
    });
    await page.goto(
        `http://127.0.0.1:${address.port}/?cookMilliseconds=${encodeURIComponent(cookMilliseconds)}`,
        { waitUntil: 'networkidle', timeout: 120_000 },
    );
    await page.waitForFunction(
        scenario => document.querySelector('#status')?.textContent?.trim() === '' &&
            (scenario === 'standard' ? window.aibouStandard : window.aibouReleaseMetrics) &&
            performance.getEntriesByName('aibou.first-frame').length > 0,
        mode,
        { timeout: 120_000 },
    );
    const adapter = await page.evaluate(() => window.aibouAdapter);
    if (!adapter || adapter.fallback || !(adapter.vendor || adapter.architecture || adapter.device) ||
        /swiftshader|llvmpipe|lavapipe|software|warp|basic render/i.test(JSON.stringify(adapter))) {
        throw new Error(`WebGPU requires an identifiable hardware adapter: ${JSON.stringify(adapter)}`);
    }
    if (pageErrors.length > 0) {
        throw new Error(`Browser runtime errors: ${pageErrors.join('; ')}`);
    }
    let result;
    if (mode === 'standard') {
        const profile = await page.evaluate(() => JSON.parse(window.aibouStandard.GetProfileJson()));
        validateStandardProfile(profile);
        const baselinePath = resultPath.replace(/\.json$/i, '-baseline.png');
        const changedPath = resultPath.replace(/\.json$/i, '-changed.png');
        const baseline = pngPixels(await page.locator('#game').screenshot({ path: baselinePath }));
        await page.evaluate(() => window.aibouStandard.SetChangedLighting(true));
        await page.evaluate(() => new Promise(resolveFrame => {
            let remaining = 8;
            const next = () => --remaining === 0 ? resolveFrame() : requestAnimationFrame(next);
            requestAnimationFrame(next);
        }));
        const changed = pngPixels(await page.locator('#game').screenshot({ path: changedPath }));
        if (baseline.width !== profile.width || baseline.height !== profile.height) {
            throw new Error(`Unexpected Standard canvas size: ${baseline.width}x${baseline.height}`);
        }
        const imageDifference = compareImages(baseline, changed);
        if (imageDifference.meanAbsoluteRgbDelta < 1 || imageDifference.changedPixelCount < 128) {
            throw new Error(`Standard lighting edit was not visible: ${JSON.stringify(imageDifference)}`);
        }

        await page.evaluate(() => window.aibouStandard.ResetFrameTimings());
        await page.waitForFunction(
            () => JSON.parse(window.aibouStandard.GetFrameTimingsJson()).frameCount >= 60,
            null,
            { timeout: 30_000 },
        );
        const frameTiming = await page.evaluate(() => JSON.parse(window.aibouStandard.GetFrameTimingsJson()));
        if (frameTiming.frameCount !== 60 || !Number.isFinite(frameTiming.mean) ||
            !Number.isFinite(frameTiming.p95) || frameTiming.mean < 0 || frameTiming.p95 < 0) {
            throw new Error(`Invalid Standard frame-submit measurements: ${JSON.stringify(frameTiming)}`);
        }
        if (pageErrors.length > 0) {
            throw new Error(`Browser runtime errors: ${pageErrors.join('; ')}`);
        }

        result = {
            formatVersion: 1,
            id: 'r12-standard',
            runner: 'browser-webgpu',
            status: 'passed',
            backend: profile.backend,
            archiveBytes: profile.archiveBytes,
            variantCount: profile.variantCount,
            metrics: {
                archiveBytes: profile.archiveBytes,
                variantCount: profile.variantCount,
                cookMilliseconds,
                frameTiming,
                imageDifference,
            },
            details: {
                adapter,
                profile,
                baselineScreenshotPath: baselinePath,
                changedScreenshotPath: changedPath,
                screenshotDimensions: { width: baseline.width, height: baseline.height },
            },
        };
    } else {
        const windowMetrics = await page.evaluate(() => window.aibouReleaseMetrics);
        if (windowMetrics.variantCount <= 0 || windowMetrics.archiveBytes <= 0 ||
            !Number.isFinite(windowMetrics.cookMilliseconds) || windowMetrics.cookMilliseconds < 0) {
            throw new Error(`Invalid packaged WebGPU probe metrics: ${JSON.stringify(windowMetrics)}`);
        }
        const screenshotPath = resultPath.replace(/\.json$/i, '.png');
        const screenshot = await page.locator('#game').screenshot({ path: screenshotPath });
        const decoded = pngPixels(screenshot);
        let coloredPixels = 0;
        for (let i = 0; i < decoded.pixels.length; i += decoded.bytesPerPixel) {
            const red = decoded.pixels[i];
            const green = decoded.pixels[i + 1];
            const blue = decoded.pixels[i + 2];
            if (green > 150 && red < 100 && blue < 150) coloredPixels++;
        }
        if (coloredPixels === 0) {
            throw new Error('The published WebGPU game did not render its expected green UI fixture.');
        }
        result = {
            formatVersion: 1,
            id: 'browser-fixtures',
            runner: 'browser-webgpu',
            status: 'passed',
            metrics: {
                variantCount: windowMetrics.variantCount,
                archiveBytes: windowMetrics.archiveBytes,
                cookMilliseconds: windowMetrics.cookMilliseconds,
            },
            details: {
                adapter,
                screenshotPath,
                nonClearPixelCount: coloredPixels,
            },
        };
        console.log(`Compiler-free browser WebGPU replay passed; rendered ${coloredPixels} fixture pixels.`);
    }
    const { writeFile } = await import('node:fs/promises');
    await writeFile(resultPath, JSON.stringify(result, null, 2));
    if (mode === 'standard') {
        console.log(
            `R12 Standard WebGPU replay passed: ${result.metrics.imageDifference.changedPixelCount} changed pixels; ` +
            `mean submit ${result.metrics.frameTiming.mean.toFixed(4)} ms.`,
        );
    }
} finally {
    if (browser) await browser.close();
    server.close();
}

function validateStandardProfile(profile) {
    const options = profile.rendererOptions ?? {};
    const noRayTracing = profile.nonRayTracing ?? {};
    const invalid = !profile.packagedArchive ||
        profile.sceneId !== 'r12-standard-light-probe-v1' ||
        profile.width !== 128 || profile.height !== 128 ||
        profile.variantCount <= 0 ||
        options.useDefault3DPasses !== 'true' ||
        options.enableSky !== 'false' ||
        options.enableSsao !== 'false' ||
        options.enableProbeGi !== 'false' ||
        options.maxShadowedSpotLights !== '0' ||
        options.enableRayTracedShadows !== 'false' ||
        options.enableRayTracedReflections !== 'false' ||
        noRayTracing.enableRayQueries !== false ||
        noRayTracing.enablePathTracing !== false ||
        noRayTracing.enableRayTracedShadows !== false ||
        noRayTracing.enableRayTracedReflections !== false ||
        !profile.passes?.includes('MainGeometryPass') ||
        profile.passes.some(pass => /RayTraced/i.test(pass));
    if (invalid) {
        throw new Error(`Standard acceptance rejected: incompatible or incomplete WebGPU profile: ${JSON.stringify(profile)}`);
    }
}

function compareImages(before, after) {
    if (before.width !== after.width || before.height !== after.height ||
        before.bytesPerPixel !== after.bytesPerPixel) {
        throw new Error('Standard before/after screenshots have different dimensions or formats.');
    }
    let total = 0;
    let changedPixelCount = 0;
    let maxChannelDelta = 0;
    for (let pixel = 0; pixel < before.pixels.length; pixel += before.bytesPerPixel) {
        let pixelDelta = 0;
        for (let channel = 0; channel < 3; channel++) {
            const delta = Math.abs(before.pixels[pixel + channel] - after.pixels[pixel + channel]);
            total += delta;
            pixelDelta += delta;
            maxChannelDelta = Math.max(maxChannelDelta, delta);
        }
        if (pixelDelta >= 12) changedPixelCount++;
    }
    return {
        meanAbsoluteRgbDelta: total / (before.width * before.height * 3),
        changedPixelCount,
        maxChannelDelta,
    };
}
