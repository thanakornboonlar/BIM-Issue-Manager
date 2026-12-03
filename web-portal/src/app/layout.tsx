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
      <head>
        <link rel="preconnect" href="https://fonts.googleapis.com" />
        <link rel="preconnect" href="https://fonts.gstatic.com" crossOrigin="anonymous" />
        <link
          href="https://fonts.googleapis.com/css2?family=JetBrains+Mono:wght@500;600;700&family=Noto+Sans+Thai:wght@400;500;600;700&family=Plus+Jakarta+Sans:wght@400;500;600;700&display=swap"
          rel="stylesheet"
        />
      </head>
      <body className="min-h-screen bg-bim-canvas font-sans leading-relaxed text-bim-ink antialiased">
        {children}
      </body>
    </html>
  );
}
