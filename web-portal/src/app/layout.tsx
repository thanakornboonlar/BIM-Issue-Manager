import type { Metadata } from "next";
import "./globals.css";

export const metadata: Metadata = {
  title: "BIM Issue Manager",
  description:
    "BIM Issue Manager Web Portal — 3D IFC Clash & Issue Tracking with Navisworks & Revit Cloud Sync",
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
      <body className="min-h-screen bg-bim-canvas font-sans leading-relaxed text-bim-ink antialiased max-lg:has-[[data-active-3d-workspace]]:min-h-dvh">
        {children}
      </body>
    </html>
  );
}
