import type { Metadata } from "next";
import "./globals.css";

export const metadata: Metadata = {
  title: "BIM Unified Workspace — Issue Manager × Room Clash Planner",
  description:
    "Unified 2D Room Clash Planner and 3D BIM Issue Manager Web Portal (Vercel + Supabase + .bimsync Schema v21)",
};

export default function RootLayout({
  children,
}: Readonly<{
  children: React.ReactNode;
}>) {
  return (
    <html lang="th">
      <body className="min-h-screen bg-bim-canvas text-bim-ink antialiased">{children}</body>
    </html>
  );
}
