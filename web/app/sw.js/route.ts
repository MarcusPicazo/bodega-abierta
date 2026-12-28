import { ROUTES } from "@/lib/routes";

export const dynamic = "force-static";

const VERSION = process.env.BUILD_VERSION ?? String(Date.now());

/**
 * Service worker, generated at build time so each release has its own cache. It keeps the app's screens and
 * files; data is kept separately, in IndexedDB (lib/db.ts). Requests to /api are never cached here.
 */
const source = `
const CACHE = "ba-shell-${VERSION}";
const ROUTES = ${JSON.stringify(ROUTES)};

self.addEventListener("install", (event) => {
  event.waitUntil((async () => {
    const cache = await caches.open(CACHE);
    const assets = new Set(["/manifest.webmanifest", "/icon-192.png"]);
    await Promise.all(ROUTES.map(async (route) => {
      const response = await fetch(route, { cache: "no-store" });
      if (!response.ok) return;
      const html = await response.clone().text();
      for (const [asset] of html.matchAll(/\\/_next\\/static\\/[^"'\\\\\\s)<>]+/g)) assets.add(asset);
      await cache.put(route, response);
    }));
    await Promise.all([...assets].map((asset) => cache.add(asset).catch(() => {})));
    await self.skipWaiting();
  })());
});

self.addEventListener("activate", (event) => {
  event.waitUntil((async () => {
    for (const key of await caches.keys()) {
      if (key.startsWith("ba-shell-") && key !== CACHE) await caches.delete(key);
    }
    await self.clients.claim();
  })());
});

self.addEventListener("fetch", (event) => {
  const { request } = event;
  const url = new URL(request.url);
  if (request.method !== "GET" || url.origin !== location.origin || url.pathname.startsWith("/api/")) return;

  if (request.mode === "navigate") {
    event.respondWith((async () => {
      const cache = await caches.open(CACHE);
      const path = url.pathname.replace(/\\/$/, "") || "/";
      try {
        const response = await fetch(request);
        if (response.ok && ROUTES.includes(path)) await cache.put(path, response.clone());
        return response;
      } catch {
        return (await cache.match(path)) ?? (await cache.match("/")) ?? Response.error();
      }
    })());
    return;
  }

  if (url.pathname.startsWith("/_next/static/") || /\\.(png|woff2|webmanifest)$/.test(url.pathname)) {
    event.respondWith((async () => {
      const hit = await caches.match(request);
      if (hit) return hit;
      const response = await fetch(request);
      if (response.ok) (await caches.open(CACHE)).put(request, response.clone());
      return response;
    })());
  }
});
`;

export function GET(): Response {
  return new Response(source, {
    headers: { "Content-Type": "application/javascript; charset=utf-8", "Cache-Control": "no-cache" },
  });
}
