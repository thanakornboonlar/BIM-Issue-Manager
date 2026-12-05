import { Suspense, type ReactNode } from "react";
import { PortalProvider } from "@/components/portal/PortalProvider";
import { isSupabaseConfigured } from "@/lib/supabase";

export default function PortalLayout({ children }: { children: ReactNode }) {
  return (
    <Suspense fallback={<main role="status" className="p-4 text-sm">Loading BIM Issue Manager…</main>}>
      <PortalProvider supabaseReady={isSupabaseConfigured()}>{children}</PortalProvider>
    </Suspense>
  );
}
