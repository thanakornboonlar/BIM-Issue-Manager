import type { Config } from "tailwindcss";

const config: Config = {
  content: [
    "./src/pages/**/*.{js,ts,jsx,tsx,mdx}",
    "./src/components/**/*.{js,ts,jsx,tsx,mdx}",
    "./src/app/**/*.{js,ts,jsx,tsx,mdx}",
  ],
  theme: {
    extend: {
      colors: {
        bim: {
          canvas: "#EEF2F7",
          surface: "#FFFFFF",
          surfaceAlt: "#F7F9FC",
          rowAlt: "#FBFCFE",
          line: "#E2E8F0",
          lineStrong: "#CBD5E1",
          ink: "#0F172A",
          ink2: "#475569",
          ink3: "#7B8794",
          brand: "#0F6CBD",
          brandDark: "#0B5AA0",
          brandSoft: "#E8F1FB",
          success: "#15803D",
          successSoft: "#E7F6EC",
          warn: "#B45309",
          warnSoft: "#FDF3E3",
          danger: "#B42318",
          dangerSoft: "#FDECEA",
          info: "#0E7490",
          infoSoft: "#E6F6F9",
          gold: "#9A6700",
          goldSoft: "#FEF9C3",
          neutralSoft: "#EEF1F5",
        },
      },
      fontFamily: {
        sans: ['"Segoe UI"', "Noto Sans Thai", "Tahoma", "sans-serif"],
      },
    },
  },
  plugins: [],
};

export default config;
