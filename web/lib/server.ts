/** Server only: where the .NET API lives. Read per request, so one build works in every environment. */
export function apiUrl(path: string): string {
  return `${(process.env.API_URL ?? "http://localhost:5080").replace(/\/$/, "")}/api/v1/${path}`;
}

/** The API limits sign-in attempts per address, so it needs the visitor's, not this server's. */
export function forwardedFor(request: Request): Record<string, string> {
  const value = request.headers.get("x-forwarded-for");
  return value ? { "X-Forwarded-For": value } : {};
}

export function unavailable(): Response {
  return Response.json({ status: 502, title: "The API did not answer." }, { status: 502 });
}
