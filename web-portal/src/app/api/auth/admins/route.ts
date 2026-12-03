import { NextRequest, NextResponse } from "next/server";
import { BUILTIN_SUPER_ADMIN_EMAILS } from "@/lib/auth-rbac";
import { authenticateWebRequest } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

const LOCKED_SUPER_ADMIN_ERROR =
  "Super Admin directory is permanently locked to the 3 system owner accounts and cannot be modified.";

export async function POST(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ error: auth.error }, { status: auth.status });
  }

  return NextResponse.json(
    {
      error: LOCKED_SUPER_ADMIN_ERROR,
      superAdmins: [...BUILTIN_SUPER_ADMIN_EMAILS],
      lockedOwnerEmails: [...BUILTIN_SUPER_ADMIN_EMAILS],
    },
    { status: 403 }
  );
}

export async function DELETE(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ error: auth.error }, { status: auth.status });
  }

  return NextResponse.json(
    {
      error: LOCKED_SUPER_ADMIN_ERROR,
      superAdmins: [...BUILTIN_SUPER_ADMIN_EMAILS],
      lockedOwnerEmails: [...BUILTIN_SUPER_ADMIN_EMAILS],
    },
    { status: 403 }
  );
}
