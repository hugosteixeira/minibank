import { NextRequest, NextResponse } from "next/server";

export const cookieName = "minibank_session";
export const cookieOptions = (request: NextRequest) => ({
  httpOnly: true,
  sameSite: "lax" as const,
  secure: request.nextUrl.protocol === "https:",
  path: "/",
});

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
