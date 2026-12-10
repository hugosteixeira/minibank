import { NextRequest } from "next/server";
import { forward, unavailable, upstream } from "@/lib/upstream";

export async function POST(request: NextRequest) {
  try {
    return forward(await upstream(request, "/auth/register"));
  } catch {
    return unavailable();
  }
}
