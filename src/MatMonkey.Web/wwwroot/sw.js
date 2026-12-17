// Cache only a public, self-contained offline document. Never store accounts, source code, API results or codes.
const cacheName = 'matmonkey-offline-1';
self.addEventListener('install', event => event.waitUntil((async () => {
    const cache = await caches.open(cacheName);
    await cache.addAll(['/offline.html', '/matui/matui.css', '/app.css', '/logo.svg', '/reconnect.js']);
    await self.skipWaiting();
})()));
self.addEventListener('activate', event => event.waitUntil((async () => {
    for (const key of await caches.keys()) {
        if (key.startsWith('matmonkey-offline-') && key !== cacheName) await caches.delete(key);
    }
    await self.clients.claim();
})()));
self.addEventListener('fetch', event => {
    const request = event.request;
    if (request.method !== 'GET' || new URL(request.url).origin !== self.location.origin) return;
    if (request.mode === 'navigate') {
        event.respondWith(fetch(request).catch(() => caches.match('/offline.html')));
    } else if (['/matui/matui.css','/logo.svg','/app.css','/reconnect.js'].includes(new URL(request.url).pathname)) {
        event.respondWith(fetch(request).catch(() => caches.match(request, { ignoreSearch: true })));
    }
});
