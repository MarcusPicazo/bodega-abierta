import { cookies } from "next/headers";
import { apiUrl, forwardedFor, unavailable } from "@/lib/server";
import type { TokenResponse } from "@/lib/types";

export const dynamic = "force-dynamic";

const COOKIE = "ba_refresh";

/**
 * login / refresh / logout. The refresh token (two weeks of access) stays in an httpOnly, SameSite=Strict
 * cookie; the page only ever receives the 15-minute access token.
 */
export async function POST(request: Request, { params }: { params: Promise<{ action: string }> }): Promise<Response> {
  const { action } = await params;
  const jar = await cookies();
  const refreshToken = jar.get(COOKIE)?.value;

  let body: unknown;
  switch (action) {
    case "login": {
      const input = (await request.json().catch(() => ({}))) as { email?: unknown; password?: unknown };
      body = { email: String(input.email ?? ""), password: String(input.password ?? "") };
      break;
    }
    case "refresh":
      if (!refreshToken) return Response.json({ status: 401 }, { status: 401 });
      body = { refreshToken };
      break;
    case "logout":
      jar.delete({ name: COOKIE, path: "/api/session" });
      if (!refreshToken) return new Response(null, { status: 204 });
      body = { refreshToken };
      break;
    default:
      return Response.json({ status: 404 }, { status: 404 });
  }

  let upstream: Response;
  try {
    upstream = await fetch(apiUrl(`auth/${action}`), {
      method: "POST",
      headers: { "Content-Type": "application/json", ...forwardedFor(request) },
      body: JSON.stringify(body),
      cache: "no-store",
    });
  } catch {
    return unavailable();
  }

  if (action === "logout") return new Response(null, { status: 204 });

  if (!upstream.ok) {
    if (action === "refresh" && upstream.status === 401) jar.delete({ name: COOKIE, path: "/api/session" });
    return Response.json(await upstream.json().catch(() => ({ status: upstream.status })), { status: upstream.status });
  }

  const tokens = (await upstream.json()) as TokenResponse;
  jar.set({
    name: COOKIE,
    value: tokens.refreshToken,
    httpOnly: true,
    sameSite: "strict",
    // Browsers treat http://localhost as secure, so this also works in development.
    secure: process.env.NODE_ENV === "production",
    path: "/api/session",
    expires: new Date(tokens.refreshTokenExpiresAt),
  });
  return Response.json(
    { accessToken: tokens.accessToken, accessTokenExpiresAt: tokens.accessTokenExpiresAt, user: tokens.user },
    { headers: { "Cache-Control": "no-store" } },
  );
}
