// Only the offline screen and what it needs to look right are ever stored.
// Pages are never cached: they hold names, emails, secret links and times that go stale.
const CACHE = "shell-v1";
const SHELL = [
    "/offline.html",
    "/css/site.css",
    "/fonts/inter-latin-400-normal.woff2",
    "/fonts/inter-latin-600-normal.woff2",
    "/fonts/oswald-latin-600-normal.woff2",
    "/icons/icon-192.png",
];

self.addEventListener("install", event => {
    event.waitUntil(caches.open(CACHE).then(cache => cache.addAll(SHELL)).then(() => self.skipWaiting()));
});

self.addEventListener("activate", event => {
    event.waitUntil(caches.keys()
        .then(keys => Promise.all(keys.filter(key => key !== CACHE).map(key => caches.delete(key))))
        .then(() => self.clients.claim()));
});

self.addEventListener("fetch", event => {
    const request = event.request;
    const url = new URL(request.url);
    if (request.method !== "GET" || url.origin !== location.origin) {
        return;
    }

    if (request.mode === "navigate") {
        event.respondWith(fetch(request).catch(() => caches.match("/offline.html")));
    } else if (SHELL.includes(url.pathname)) {
        // The network first, so a new release is seen at once.
        event.respondWith(fetch(request).catch(() => caches.match(url.pathname)));
    }
});
