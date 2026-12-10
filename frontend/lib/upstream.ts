import { NextRequest, NextResponse } from "next/server";

export const cookieName = "minibank_session";
export const cookieOptions = (request: NextRequest) => ({
  httpOnly: true,
  sameSite: "lax" as const,
  secure: request.nextUrl.protocol === "https:",
  path: "/",
});

/**
 * CSRF guard for mutations: a browser always sends Origin on POST/DELETE, and it must be this app.
 * SameSite=Lax alone still lets a sibling origin on the same site post with the cookie.
 */
export function crossOrigin(request: NextRequest) {
  if (request.method === "GET" || request.method === "HEAD") return null;
  const origin = request.headers.get("origin");
  if (origin === null) return null; // not a browser: no ambient cookie to abuse
  let host: string | null = null;
  try { host = new URL(origin).host; } catch { /* malformed Origin is rejected below */ }
  return host !== null && host === request.headers.get("host")
    ? null
    : NextResponse.json({ code: "forbidden_origin" }, { status: 403, headers: { "Cache-Control": "no-store" } });
}

export function unavailable() {
  return NextResponse.json({ code: "service_unavailable" }, { status: 502, headers: { "Cache-Control": "no-store" } });
}

export async function upstream(request: NextRequest, path: string, token?: string) {
  const url = new URL(path, process.env.API_URL ?? "http://localhost:8080");
  url.search = request.nextUrl.search;
  const headers = new Headers();
  for (const name of ["Content-Type", "Idempotency-Key"]) {
    const value = request.headers.get(name);
    if (value !== null) headers.set(name, value);
  }
  if (token) headers.set("Authorization", `Bearer ${token}`);
  return fetch(url, {
    method: request.method, headers, body: request.body ? await request.text() : undefined,
    cache: "no-store", redirect: "error", signal: request.signal,
  });
}

export function forward(response: Response) {
  const headers = new Headers({ "Cache-Control": "no-store" });
  for (const name of ["Content-Type", "Idempotent-Replayed"]) {
    const value = response.headers.get(name);
    if (value !== null) headers.set(name, value);
  }
  return new NextResponse(response.body, { status: response.status, headers });
}
