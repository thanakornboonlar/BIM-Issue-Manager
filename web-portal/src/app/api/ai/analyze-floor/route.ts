import { NextResponse } from "next/server";

export async function POST(request: Request) {
  try {
    const body = (await request.json()) as {
      floorCode?: string;
      imageDataUrl?: string;
    };

    const floorCode = String(body.floorCode ?? "L02");
    const geminiKey = process.env.GEMINI_API_KEY?.trim() ?? "";

    if (geminiKey && body.imageDataUrl?.startsWith("data:image/")) {
      const m = /^data:(image\/[a-zA-Z0-9+]+);base64,(.+)$/.exec(body.imageDataUrl);
      if (m) {
        const mimeType = m[1];
        const b64 = m[2];
        const endpoint = `https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent?key=${encodeURIComponent(geminiKey)}`;
        const prompt =
          'Detect rooms in this architectural floor plan and return strict JSON array of objects: [{"code":"RM-01","roomName":"...","zone":"CARE|MEP|CIRC|GENERAL","confidence":0.9,"polygons":[[{"x":10,"y":10},{"x":40,"y":10},{"x":40,"y":40},{"x":10,"y":40}]]}] where coordinates x and y are percentages 0..100.';

        const resp = await fetch(endpoint, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            contents: [
              {
                parts: [
                  { text: prompt },
                  { inline_data: { mime_type: mimeType, data: b64 } },
                ],
              },
            ],
            generationConfig: { responseMimeType: "application/json" },
          }),
        });

        if (resp.ok) {
          const payload = (await resp.json()) as {
            candidates?: Array<{ content?: { parts?: Array<{ text?: string }> } }>;
          };
          const rawJson = payload.candidates?.[0]?.content?.parts?.[0]?.text ?? "[]";
          const parsed = JSON.parse(rawJson) as Array<Record<string, unknown>>;
          const normalized = parsed.map((c, idx) => ({
            id: `ai-${idx + 1}`,
            code: String(c.code ?? `RM-AI-${idx + 1}`),
            roomName: String(c.roomName ?? `Detected Room ${idx + 1}`),
            zone: String(c.zone ?? "GENERAL"),
            confidence: Number(c.confidence ?? 0.85),
            polygons: Array.isArray(c.polygons) ? c.polygons : [],
            verified: false,
            selected: false,
          }));
          return NextResponse.json({
            ok: true,
            provider: "gemini-2.5-flash",
            note: `Detected ${normalized.length} candidate(s) on ${floorCode} via Gemini Vision — verify before import.`,
            candidates: normalized,
          });
        }
      }
    }

    // Local Preview / Deterministic Demo Candidates when GEMINI_API_KEY or floor image is absent
    return NextResponse.json({
      ok: true,
      provider: "preview-review-gate",
      note: `Local Preview AI Review (${floorCode}): กดยืนยัน (Verify) เฉพาะห้องที่ต้องการนำเข้า (ตั้ง GEMINI_API_KEY ใน Vercel Env เพื่อวิเคราะห์ภาพจริง)`,
      candidates: [
        {
          id: "cand-1",
          code: "RM-AI-206",
          roomName: "Sterile Storage Bay",
          zone: "CARE",
          confidence: 0.94,
          polygons: [
            [
              { x: 72, y: 62 },
              { x: 94, y: 62 },
              { x: 94, y: 92 },
              { x: 72, y: 92 },
            ],
          ],
          verified: false,
          selected: false,
        },
        {
          id: "cand-2",
          code: "RM-AI-207",
          roomName: "MEP Valve Closet",
          zone: "MEP-Core",
          confidence: 0.89,
          polygons: [
            [
              { x: 42, y: 12 },
              { x: 56, y: 12 },
              { x: 56, y: 28 },
              { x: 42, y: 28 },
            ],
          ],
          verified: false,
          selected: false,
        },
      ],
    });
  } catch (err) {
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "AI analysis failed", candidates: [] },
      { status: 400 }
    );
  }
}
