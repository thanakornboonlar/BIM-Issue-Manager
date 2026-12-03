import { NextResponse } from "next/server";
import { verifyR2Connection } from "@/lib/r2-storage";

export const dynamic = "force-dynamic";

export async function GET() {
  const status = await verifyR2Connection();
  return NextResponse.json(status, { status: status.ok ? 200 : 200 });
}
