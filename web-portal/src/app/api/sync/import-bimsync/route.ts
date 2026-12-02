import { NextResponse } from "next/server";
import { parseBimsyncArchive } from "@/lib/bimsync-parser";
import { DEMO_FLOORS, DEMO_ROOMS } from "@/lib/demo-data";

export async function POST(request: Request) {
  try {
    const formData = await request.formData();
    const file = formData.get("file");
    if (!(file instanceof File)) {
      return NextResponse.json({ error: "Missing .bimsync file upload field named 'file'." }, { status: 400 });
    }

    const bytes = await file.arrayBuffer();
    const parsed = await parseBimsyncArchive(bytes, DEMO_FLOORS, DEMO_ROOMS, false);

    return NextResponse.json({
      ok: true,
      summary: parsed.summary,
      issueIds: parsed.issues.map((i) => i.id),
      sampleIssues: parsed.issues.slice(0, 10).map((i) => ({
        id: i.id,
        displayId: i.displayId,
        title: i.title,
        status: i.status,
        roomId: i.roomId ?? null,
        imageCount: i.images.length,
      })),
    });
  } catch (err) {
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to parse .bimsync package." },
      { status: 400 }
    );
  }
}
