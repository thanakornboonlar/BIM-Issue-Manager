import type { Config } from "tailwindcss";

const config: Config = {
  content: [
    "./src/pages/**/*.{js,ts,jsx,tsx,mdx}",
    "./src/components/**/*.{js,ts,jsx,tsx,mdx}",
    "./src/app/**/*.{js,ts,jsx,tsx,mdx}",
    "./src/lib/**/*.{js,ts,jsx,tsx,mdx}",
  ],
  theme: {
    extend: {
      colors: {
        bim: {
          canvas: "#F8FAFC",
          surface: "#FFFFFF",
          surfaceAlt: "#F1F5F9",
          rowAlt: "#F8FAFC",
          line: "#E2E8F0",
          lineStrong: "#CBD5E1",
          ink: "#0F172A",
          ink2: "#334155",
          ink3: "#64748B",
          brand: "#0369A1",
          brandDark: "#075985",
          brandSoft: "#E0F2FE",
          success: "#15803D",
          successSoft: "#F0FDF4",
          warn: "#B45309",
          warnSoft: "#FFFBEB",
          danger: "#DC2626",
          dangerDark: "#B91C1C",
          dangerSoft: "#FEF2F2",
          info: "#0E7490",
          infoSoft: "#ECFEFF",
          gold: "#A16207",
          goldSoft: "#FEFCE8",
          neutralSoft: "#F1F5F9",
        },
      },
      fontFamily: {
        sans: ['"Plus Jakarta Sans"', '"Noto Sans Thai"', '"Segoe UI"', "sans-serif"],
        mono: ['"JetBrains Mono"', "Consolas", "monospace"],
      },
    },
  },
  plugins: [],
};

export default config;
