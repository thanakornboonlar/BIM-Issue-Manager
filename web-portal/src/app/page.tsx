import { UnifiedWorkspace } from "@/components/UnifiedWorkspace";
import { isSupabaseConfigured } from "@/lib/supabase";

export default function HomePage() {
  const supabaseReady = isSupabaseConfigured();
  return <UnifiedWorkspace supabaseReady={supabaseReady} />;
}
