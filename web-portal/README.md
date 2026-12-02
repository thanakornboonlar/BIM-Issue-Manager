# Unified BIM Web Portal (`BIM-Room-Clash-Planner` × `BIM Issue Manager`)

Next.js App Router web portal ready for **Vercel + Supabase + Cloudflare R2**:
- Integrates `room-core.js` concave polygon validation & checklist logic from **BIM-Room-Clash-Planner**.
- Parses native **`.bimsync` v2** packages (including Schema v21 `ImageRole` Before/After, `PinMetersX/Y/Z`, `ElementRefs`, `Watchers`, `team_directory.json`) from **BIM Issue Manager v3.6.1.0**.
- Projects 3D issues directly onto calibrated 2D floor plans and links rooms with automatic `Hold` / `In Review` / `Cleared` status rollup.

## Local Development

```powershell
cd web-portal
npm.cmd install
npm.cmd test
npm.cmd run dev
```

## Database & Migration Setup

1. Run `supabase/migrations/001_unified_bim_schema.sql` inside your Supabase SQL Editor.
2. Copy `.env.example` to `.env.local` and set Supabase / R2 credentials.
3. Migrate existing GAS Sheets data with SHA-256 verification:
   ```powershell
   npm.cmd run migrate:gas -- .\path\to\gas-export.json
   ```
4. Deploy on **Vercel** (`Root Directory: web-portal`).
