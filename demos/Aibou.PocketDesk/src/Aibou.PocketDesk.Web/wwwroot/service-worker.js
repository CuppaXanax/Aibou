const CACHE_PREFIX = 'aibou-pocketdesk-pwa-';
const CACHE_NAME = `${CACHE_PREFIX}v1`;
const SHELL_ASSETS = ['./', './index.html', './manifest.webmanifest'];

self.addEventListener('install', event => {
    event.waitUntil(caches.open(CACHE_NAME).then(cache => cache.addAll(SHELL_ASSETS)));
    self.skipWaiting();
});

self.addEventListener('activate', event => {
    event.waitUntil((async () => {
        for (const name of await caches.keys()) {
            if (name.startsWith(CACHE_PREFIX) && name !== CACHE_NAME) await caches.delete(name);
        }
        await self.clients.claim();
    })());
});

self.addEventListener('fetch', event => {
    const request = event.request;
    if (request.method !== 'GET' || new URL(request.url).origin !== self.location.origin) return;

    event.respondWith((async () => {
        const cache = await caches.open(CACHE_NAME);
        const cached = await cache.match(request);
        try {
            const response = await fetch(request);
            if (response.ok && response.type === 'basic') {
                try {
                    await cache.put(request, response.clone());
                } catch {
                    // Keep the online response usable when the offline cache is full.
                }
            }
            return response;
        } catch {
            if (cached) return cached;
            if (request.mode === 'navigate') return cache.match('./index.html');
            throw new Error(`Offline resource unavailable: ${request.url}`);
        }
    })());
});
