"use client";

import { ApiError, OfflineError, type Problem } from "./errors";
import { getAccessToken, getUser } from "./session";
import type { Paged } from "./types";

interface Options {
  method?: "GET" | "POST" | "PUT";
  body?: unknown;
  /** The version of the last read, for endpoints that require If-Match. */
  version?: string;
}

export async function api<T>(path: string, options: Options = {}): Promise<T> {
  let response = await send(path, options, false);
  if (response.status === 401) response = await send(path, options, true);

  if (response.status >= 502 && response.status <= 504) throw new OfflineError();
  if (!response.ok) {
    throw new ApiError(response.status, (await response.json().catch(() => ({}))) as Problem);
  }
  return (response.status === 204 ? undefined : await response.json()) as T;
}

async function send(path: string, { method = "GET", body, version }: Options, forceRefresh: boolean): Promise<Response> {
  const token = await getAccessToken(forceRefresh);
  const headers: Record<string, string> = {
    Authorization: `Bearer ${token}`,
    // The API still resolves the food bank from this header and rejects it if it differs from the token.
    "X-FoodBank-Id": getUser()?.foodBankId ?? "",
  };
  if (body !== undefined) headers["Content-Type"] = "application/json";
  if (version) headers["If-Match"] = `"${version}"`;

  try {
    return await fetch(`/api/v1/${path}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      cache: "no-store",
    });
  } catch {
    throw new OfflineError();
  }
}

/** Every page of a paged endpoint (the API returns at most 100 rows per page). */
export async function apiAll<T>(path: string, maxPages = 30): Promise<T[]> {
  const items: T[] = [];
  const separator = path.includes("?") ? "&" : "?";
  for (let page = 1; page <= maxPages; page++) {
    const result = await api<Paged<T>>(`${path}${separator}page=${page}&pageSize=100`);
    items.push(...result.items);
    if (result.items.length === 0 || items.length >= result.totalCount) break;
  }
  return items;
}
