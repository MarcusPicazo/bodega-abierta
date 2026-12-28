"use client";

import { ApiError, OfflineError, type Problem } from "./errors";
import type { User } from "./types";

/**
 * The access token lives in memory only. The refresh token is in an httpOnly cookie that this code cannot
 * read (see app/api/session). The user's profile is kept so the app can open without a connection.
 */
const PROFILE_KEY = "ba.user";
const EVENT = "ba:session";

let access: { token: string; expiresAt: number } | null = null;
let refreshing: Promise<string> | null = null;
let cachedRaw: string | null = null;
let cachedUser: User | null = null;

export function getUser(): User | null {
  if (typeof window === "undefined") return null;
  let raw: string | null = null;
  try {
    raw = localStorage.getItem(PROFILE_KEY);
  } catch {
    return cachedUser;
  }
  if (raw !== cachedRaw) {
    cachedRaw = raw;
    cachedUser = raw ? (JSON.parse(raw) as User) : null;
  }
  return cachedUser;
}

export function onSessionChange(listener: () => void): () => void {
  window.addEventListener(EVENT, listener);
  window.addEventListener("storage", listener);
  return () => {
    window.removeEventListener(EVENT, listener);
    window.removeEventListener("storage", listener);
  };
}

function setUser(user: User | null) {
  try {
    if (user) localStorage.setItem(PROFILE_KEY, JSON.stringify(user));
    else localStorage.removeItem(PROFILE_KEY);
  } catch {
    // Private mode without storage: the session works until the tab is closed.
    cachedUser = user;
  }
  window.dispatchEvent(new Event(EVENT));
}

interface SessionResponse {
  accessToken: string;
  accessTokenExpiresAt: string;
  user: User;
}

async function call(action: "login" | "refresh" | "logout", body?: unknown): Promise<Response> {
  let response: Response;
  try {
    response = await fetch(`/api/session/${action}`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body ?? {}),
    });
  } catch {
    throw new OfflineError();
  }
  if (response.status >= 502 && response.status <= 504) throw new OfflineError();
  return response;
}

async function accept(response: Response): Promise<string> {
  if (!response.ok) {
    throw new ApiError(response.status, (await response.json().catch(() => ({}))) as Problem);
  }
  const session = (await response.json()) as SessionResponse;
  access = { token: session.accessToken, expiresAt: Date.parse(session.accessTokenExpiresAt) };
  setUser(session.user);
  return session.accessToken;
}

export async function login(email: string, password: string): Promise<User> {
  const response = await call("login", { email, password });
  if (response.status === 401) throw new Error("El correo o la contraseña no coinciden.");
  await accept(response);
  return getUser()!;
}

export async function logout(): Promise<void> {
  access = null;
  try {
    await call("logout");
  } catch {
    // Without a connection the cookie expires on its own; this device already forgot the user.
  }
  setUser(null);
}

/**
 * Refresh tokens are single use and re-using one closes the session, so only one refresh may run at a time,
 * also across tabs (navigator.locks).
 */
function refresh(): Promise<string> {
  refreshing ??= (async () => {
    const run = async () => {
      const response = await call("refresh");
      if (response.status === 401) {
        access = null;
        setUser(null);
      }
      return accept(response);
    };
    try {
      return navigator.locks ? await navigator.locks.request("ba-refresh", run) : await run();
    } finally {
      refreshing = null;
    }
  })();
  return refreshing;
}

export async function getAccessToken(force = false): Promise<string> {
  if (!force && access && access.expiresAt - Date.now() > 30_000) return access.token;
  return refresh();
}
