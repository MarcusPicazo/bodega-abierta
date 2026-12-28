import { apiUrl, forwardedFor, unavailable } from "@/lib/server";

export const dynamic = "force-dynamic";

const FORWARDED = ["authorization", "x-foodbank-id", "if-match", "content-type"];

/** Same-origin door to the API: no CORS, and the API can stay off the public internet. */
async function proxy(request: Request, { params }: { params: Promise<{ path: string[] }> }): Promise<Response> {
  const { path } = await params;
  // Sign-in goes through /api/session, which keeps the refresh token away from the browser's scripts.
  if (path[0] === "auth" || path.some((segment) => segment === ".." || segment === ".")) {
    return Response.json({ status: 404 }, { status: 404 });
  }

  const headers = new Headers(forwardedFor(request));
  for (const name of FORWARDED) {
    const value = request.headers.get(name);
    if (value) headers.set(name, value);
  }

  try {
    const upstream = await fetch(apiUrl(path.map(encodeURIComponent).join("/")) + new URL(request.url).search, {
      method: request.method,
      headers,
      body: request.method === "GET" ? undefined : await request.arrayBuffer(),
      cache: "no-store",
      redirect: "manual",
    });
    const out = new Headers({ "Cache-Control": "no-store" });
    for (const name of ["content-type", "etag"]) {
      const value = upstream.headers.get(name);
      if (value) out.set(name, value);
    }
    return new Response(upstream.status === 204 ? null : upstream.body, { status: upstream.status, headers: out });
  } catch {
    return unavailable();
  }
}

export { proxy as GET, proxy as POST, proxy as PUT };
