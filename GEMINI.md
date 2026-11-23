# Workspace Rules — BIM Issue Manager

## Mandatory UI Mockup Rule (All Models)

When creating, updating, or prototyping **any UI mockup** (HTML artifact, generative UI widget, interactive prototype, or WinForms layout preview) in this workspace, **always use the exact UI theme and design conventions from [BIMIssueManager-Design.md](./BIMIssueManager-Design.md) (Section 4.4) and [Presentation/UiTheme.cs](./Presentation/UiTheme.cs)**:

- **Color Tokens (`Presentation/UiTheme.cs`)**:
  - `Canvas`: `#EEF2F7`
  - `Surface`: `#FFFFFF`
  - `SurfaceAlt`: `#F7F9FC`
  - `RowAlternate`: `#FBFCFE`
  - `Line` / `LineStrong`: `#E2E8F0` / `#CBD5E1`
  - `Ink` / `Ink2` / `Ink3`: `#0F172A` / `#475569` / `#7B8794`
  - `Brand` / `BrandDark` / `BrandSoft`: `#0F6CBD` / `#0B5AA0` / `#E8F1FB`
  - `Success` / `SuccessSoft`: `#15803D` / `#E7F6EC`
  - `Warn` / `WarnSoft`: `#B45309` / `#FDF3E3`
  - `Danger` / `DangerSoft`: `#B42318` / `#FDECEA`
  - `Info` / `InfoSoft`: `#0E7490` / `#E6F6F9`
  - `Gold` / `GoldSoft`: `#9A6700` / `#FEF9C3`
  - `NeutralSoft`: `#EEF1F5`
- **Typography**: `Segoe UI` (`9pt` Body, `9pt Bold` Emphasized, `8.25pt` Small/Meta, `7.5pt Bold` Micro/Caption, `10.5pt Bold` Section Title, `14pt Bold` Heading, `20pt` Metric).
- **Layout & Branding Conventions (`BIMIssueManager-Design.md` §4)**:
  - Light-mode surface palette (`Canvas` `#EEF2F7` backdrop with crisp white `#FFFFFF` cards/panels and `1px` `#E2E8F0` borders) — do not invent off-theme dark palettes unless explicitly requested by the user.
  - Brand logo mark: white `"B"` inside `#0F6CBD` rounded square (`24%` radius).
  - Status, priority, and activity states must always pair color with clear pill/text labels (never color alone); overdue dates use `Danger` (`#B42318`) bold.
  - Maintain consistent WinForms-compatible control proportions (`30px` filter/toolbar controls, `1px` flat borders, rounded pills, right-aligned primary action + Cancel).
- Before building a new mockup, verify exact design rules and component patterns in [BIMIssueManager-Design.md](./BIMIssueManager-Design.md) and [Presentation/UiTheme.cs](./Presentation/UiTheme.cs).
