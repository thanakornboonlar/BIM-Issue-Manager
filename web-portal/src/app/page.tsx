import { redirect } from "next/navigation";
import { resolveLegacyRootRedirect } from "@/lib/portal-routes";

export default async function HomePage({
  searchParams,
}: {
  searchParams: Promise<Record<string, string | string[] | undefined>>;
}) {
  redirect(resolveLegacyRootRedirect(await searchParams));
}
