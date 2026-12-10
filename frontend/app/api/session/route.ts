import { NextRequest, NextResponse } from "next/server";
import { cookieName, cookieOptions, crossOrigin, forward, unavailable, upstream } from "@/lib/upstream";

export async function POST(request: NextRequest) {
  const forbidden = crossOrigin(request);
  if (forbidden) return forbidden;
  try {
    const response = await upstream(request, "/auth/login");
    if (!response.ok) return forward(response);
    const { accessToken, expiresAt } = await response.json();
    const maxAge = Math.floor((Date.parse(expiresAt) - Date.now()) / 1000);
    if (typeof accessToken !== "string" || !accessToken || !Number.isFinite(maxAge) || maxAge <= 0) return unavailable();
    const result = new NextResponse(null, { status: 204, headers: { "Cache-Control": "no-store" } });
    result.cookies.set(cookieName, accessToken, { ...cookieOptions(request), maxAge });
    return result;
  } catch {
    return unavailable();
  }
}

export function DELETE(request: NextRequest) {
  const forbidden = crossOrigin(request);
  if (forbidden) return forbidden;
  const result = new NextResponse(null, { status: 204, headers: { "Cache-Control": "no-store" } });
  result.cookies.set(cookieName, "", { ...cookieOptions(request), maxAge: 0 });
  return result;
}
