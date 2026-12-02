import { NextResponse } from "next/server";
import { isSupabaseConfigured } from "@/lib/supabase";

export async function GET() {
  return NextResponse.json({
    ok: true,
    service: "bim-unified-web-portal",
    schemaTarget: "sqlite-v21-plus-room-planner-v3.1",
    supabaseConfigured: isSupabaseConfigured(),
    timestampUtc: new Date().toISOString(),
  });
}
