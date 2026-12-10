import { NextRequest } from "next/server";
import { crossOrigin, forward, unavailable, upstream } from "@/lib/upstream";

export async function POST(request: NextRequest) {
  const forbidden = crossOrigin(request);
  if (forbidden) return forbidden;
  try {
    return forward(await upstream(request, "/auth/register"));
  } catch {
    return unavailable();
  }
}
