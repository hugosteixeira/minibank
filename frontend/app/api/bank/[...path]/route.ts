import { NextRequest, NextResponse } from "next/server";
import { cookieName, crossOrigin, forward, unavailable, upstream } from "@/lib/upstream";

type Context = { params: Promise<{ path: string[] }> };

const getPaths = new Set(["accounts/me", "accounts/me/statement", "notifications"]);
const postPaths = new Set(["accounts", "accounts/me/deposits", "accounts/me/withdrawals", "accounts/me/transfers"]);
const readPath = /^notifications\/[\da-f]{8}-[\da-f]{4}-[\da-f]{4}-[\da-f]{4}-[\da-f]{12}\/read$/i;

async function proxy(request: NextRequest, { params }: Context) {
  const { path } = await params;
  const route = path.map(encodeURIComponent).join("/");
  const allowed = request.method === "GET" ? getPaths.has(route) : postPaths.has(route) || readPath.test(route);
  const headers = { "Cache-Control": "no-store" };
  if (!allowed) return new NextResponse(null, { status: 404, headers });
  const forbidden = crossOrigin(request);
  if (forbidden) return forbidden;
  const token = request.cookies.get(cookieName)?.value;
  if (!token) return new NextResponse(null, { status: 401, headers });
  try {
    return forward(await upstream(request, `/${route}`, token));
  } catch {
    return unavailable();
  }
}

export { proxy as GET, proxy as POST };
