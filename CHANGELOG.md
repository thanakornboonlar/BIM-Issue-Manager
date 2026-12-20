# BIM Issue Manager — ประวัติการพัฒนาและฟีเจอร์ใหม่แต่ละเวอร์ชัน (Release Notes)

เอกสารสรุปรายละเอียดฟีเจอร์ใหม่และการอัปเกรดโครงสร้างฐานข้อมูล SQLite ของปลั๊กอิน **BIM Issue Manager** สำหรับ **Autodesk Navisworks Manage 2027 & Autodesk Revit 2025–2027** ตั้งแต่เวอร์ชัน `1.0.0.0` จนถึงเวอร์ชันล่าสุด `4.1.0.2`

---

## ภาพรวมวิวัฒนาการเวอร์ชันสำคัญ

| Version | ไฮไลต์หลัก | Schema | ตัวติดตั้ง (Installer) |
|---|---|---:|---|
| **v4.1.0.2** | **Cross-System Deduplication, Dead-Code Cleanup & Modular Splits**: ปรับเพดานไฟล์แนบเป็น 25 MB ตรงกันทั้ง Web/Desktop (รวมศูนย์ที่ `cloud-sync-shared.ts` & `IssueAttachmentService`), รวมตัวอ่าน/ตรวจ Custom Field ที่ `CustomFieldControlHelper` (แก้ Revit Checkbox ว่าง), หยุดเขียนตาราง Relational Cloud ที่ไม่มีคนอ่าน + ลบไฟล์/โค้ดตาย (`gas-import.ts`, `room-csv-export.ts`, `cloud-issues-relational.ts`, v3.x pull/watermark helpers), และแยก `IssueDatabase` / `IssueManagerControl` / `viewport-bounds.ts` | v24 | `BIMIssueManager-Setup-4.1.0.2.exe` |
| **v4.1.0.1** | **Security, Cloud-Direct Sync Integrity & Full-Stack Audit Hardening**: แก้โหลดไฟล์แนบ Cloud-Direct (`files/`), ปิดช่องโหว่สวมรอยชื่อซ้ำ + ล็อก RLS/Realtime (Migration 017) + Global Suspend + ตรวจขนาด R2/stream + Outbox เก็บงานบน HTTP 401 + กัน LWW ทับ `closedBy`, แก้ Tombstone 403 ค้าง + ล็อก Pull กันทับงาน Save + ล้างค่า Custom Fields/Pin/Camera/Refs + เชื่อมคิว Quarantine + ตรวจ Origin + 3-way merge `settings.xml`, ปรับสิทธิ์ Navisworks ตรง Revit + คง Custom Fields ที่ซ่อนใน Revit + กัน Crash Backup/Restore + แคช Thumbnail ว่าง + retry ตัวถอนการติดตั้ง + CI/Repo cleanup | v24 | `BIMIssueManager-Setup-4.1.0.1.exe` |
| **v4.1.0.0** | **Cloud-Direct Sync Hardening (Schema v24), Durable Web Outbox, Backup Sync Recovery & CI**: Outbox แยกโครงการ/อาคาร (`Pending`/`InFlight`/`MutationVersion` + `AsyncLocal`), แยก Cursor `LastPushedRevision`/`LastAppliedRevision`, กันส่งข้ามอาคาร, แบ่ง Batch (`200 รายการ / 8 MB`) + `batchId` Idempotency + คิวกักกัน 403 (`QuarantinedCloudMutations`) & คิวโหลดรูปซ้ำ (`PendingMediaDownloads`), ล้าง Revision/คิวเมื่อ Restore & Clone, Web Safe IFC Delete + IndexedDB Outbox + `Closed` เฉพาะ Admin + กริด 3D 4 ด้าน และ GitHub CI + `Verify-All.ps1` | v24 | `BIMIssueManager-Setup-4.1.0.0.exe` |
| **v4.0.1.0** | **Revit Dockable Pane Overhaul & Unified Desktop Design System**: ปรับ Header Revit 2 ชั้นไม่ทับซ้อน (`280–580px`), รวมวิธีสร้างประเด็นในปุ่ม `+ New \| ▾` Split-Button พร้อม Shared Templates, อัปเกรด `RevitNewIssueForm` (Status, Type/Subtype, Root Cause, Start/Due Date, Custom Fields, Markup, Attachments, Draft Recovery + แก้ `Cancel`) และจัดทำ `design-system/desktop/` กลาง | v22 | `BIMIssueManager-Setup-4.0.1.0.exe` |
| **v4.0.0.1** | **Navisworks Cloud-Direct Status Bar Fix, Revit Manual Badge & Legacy Conflict Cleanup**: แก้แถบล่าง Navisworks แสดง `○ ออฟไลน์` ของ OneDrive ค้างเมื่อเชื่อม Cloud-Direct (แสดง `Cloud · rev #N` พร้อม Rich Tooltip EN/TH), เพิ่มป้าย `Cloud · Manual` ใน Revit และล้างไฟล์ `.bimsync` ขัดแย้งค้างจาก v3.x อัตโนมัติหลังเข้าโหมด Cloud-Direct | v22 | `BIMIssueManager-Setup-4.0.0.1.exe` |
| **v4.0.0.0** | **Cloud-Direct API & SQLite Schema v22 Read/Offline Cache + Outbox**: ยกระดับ Cloud Sync (Navisworks & Revit) เป็น Cloud-Direct API (`/api/cloud-sync/snapshot`, `/api/cloud-sync/mutate`, `/api/cloud-sync/media-presign`) ยิงแก้ไขรายฟิลด์ตรงเข้า Supabase + Cloudflare R2 โดยไม่ใช้ `.bimsync` ใน Cloud Sync (ลดการชนกันเมื่อแก้คนละฟิลด์, อัปเกรด SQLite Schema v22 เพิ่ม `CloudSyncState` + `PendingCloudMutations` คิวออฟไลน์, ซิงก์ทันที 800ms/10s, รักษา Draft/`RevitUniqueId`/`.nwf` ViewpointReference, คง Manual `.bimsync` และ OneDrive) | v22 | `BIMIssueManager-Setup-4.0.0.0.exe` |
| **v3.11.0.5** | **Wave 4 Desktop Navisworks/Revit Parity, Security & Installer Isolation**: ล็อกสิทธิ์ RBAC ครบทั้ง Metadata/Grid/Priority/Batch + โหมด Viewer Pull-Only ทั้ง Navisworks/Revit, ซิงก์ `ActiveCoordinateMode` & เพิ่มป้าย Draft/Publish/Edit/Delete พร้อม Lifecycle/Pushpin Queue ฝั่ง Revit, กัน ZIP Bomb ใน `.bimsync`/`.xlsx` + ล้าง XML Control Chars, กัน Batch Import `DoEvents` Re-entrancy + Retry `.operation` Lock, จัดลำดับ `RevitUniqueId` ก่อน `ElementId` และใส่ `--no-revit` ใน Navisworks UninstallString | v21 | `BIMIssueManager-Setup-3.11.0.5.exe` |
| **v3.11.0.4** | **Wave 3 Web Frontend, 3D Engine Memory/Context & Draft Isolation**: แก้ Pending Edit Eviction กัน Clock Skew + อัปเดต `canonicalDisplayIds`, ปกป้อง Shared 3D Materials & คืน VRAM ครบชุด + กู้คืน WebGL Context Loss + O(1) IFC Streaming, แก้ Stale Closure, แยกสิทธิ์ Draft (`isPublished = false`) ครบ API/UI/Report/Notification, รวม Queue Metadata ครบทุกฟิลด์ และจัดการ `closedBy`/`closedAtUtc` เมื่อเปลี่ยนหรือ Merge สถานะ | v21 | `BIMIssueManager-Setup-3.11.0.4.exe` |
| **v3.11.0.3** | **Wave 2 Sync Integrity, Security & Anti-Freeze**: บังคับ Staging/Receipt/Archive-Only R2 + ห้ามเขียนทับ `packageId`, กัน ZIP Bomb & ขนาดไฟล์ 64 MB, กัน Timeline ID case mismatch/tamper + Fail-Closed Auth/RBAC, คืน R1 Presence ให้ `DueDate`/`IssueType`, เข้ารหัส Token ด้วย DPAPI + บังคับ HTTPS, นับลำดับการแก้ไขระหว่าง Push, ย้อน Watermark ใน Quarantine Retry และยกเลิก HTTP ทันทีใน `Dispose()` + กันซิงก์ข้ามเอกสารใน Revit | v21 | `BIMIssueManager-Setup-3.11.0.3.exe` |
| **v3.11.0.2** | **Security & RLS Hardening, R7 RBAC Fix, Revit Runtime Guard & Web Portal Edit/Preset Parity**: ปิดช่องโหว่ Supabase RLS (`016_rls_and_suspend_hardening.sql`) + Global Suspend Revocation, แก้ R7 Identity/DisplayName Spoofing บนเว็บ, ตรวจ `verificationUrl` ใน `DesktopSignInForm`, เพิ่ม Dynamic Runtime Path + Installer .NET 8/.NET 10 Guard ให้ Revit, และเพิ่ม Web Edit Issue Modal, 3D Pushpin Settings, Free Orbit และ `PresetComboBox` Type/Subtype | v21 | `BIMIssueManager-Setup-3.11.0.2.exe` |
| **v3.11.0.1** | **Non-Blocking Async Cloud Sync, Revit Modal Owner Fix & Web 3D/UX Polish**: ย้าย Ping/SyncNow เป็น Async พร้อม `CancellationToken` (กด Cancel/X ได้ทันทีโดยไม่ค้างหน้าจอ) ทั้ง Revit และ Navisworks, ผูก Revit DockablePane Modal Owner กับ `MainWindowHandle`, แก้ `&&` เกินใน Cloud Picker, และแก้ Web 3D Highlight/Isolate สำหรับโมเดล Revit/Async + Whole Building Section Box + Compact Header/Pills/Drawer + Mobile Scroll | v21 | `BIMIssueManager-Setup-3.11.0.1.exe` |
| **v3.11.0.0** | **Unified Cloud Team Directory (Migration `015`), Cloud-First UI, Web 3D Navisworks Orbit/Zoom & Clash/Viewpoint Parity**: รวมรายชื่อทีม (`directory_role`/`department`/`discipline_code`), Role Presets และ Clash Auto-Assign Rules ไว้ที่ Supabase เป็นจุดเดียวผ่าน `/api/cloud-sync/team-directory` แก้คนซ้ำใน `@Mention`, ซ่อน Legacy OneDrive Channel ไว้ใน Settings (`ShowLegacyOneDriveSync`), ยกเครื่อง Web 3D Orbit แบบ Off-Axis Pivot (ไม่กระชาก) + ปุ่ม Select/Orbit/Pan + Smooth AABB Scroll Zoom (~24%/notch), เพิ่ม Batch Pre-fill Modal + Image Markup Canvas + Auto-Assign บน Web Clash และเพิ่ม `CameraPose.SectionBox` Fallback + คำสั่ง Materialize Saved Viewpoints บน Navisworks | v21 | `BIMIssueManager-Setup-3.11.0.0.exe` |
| **v3.10.0.0** | **Cross-System Reliability, Server RBAC, 3D Precision, R2 Compaction & Realtime Handshake (`R1`–`R16`)**: รวม Cloud `ChannelId` รายอาคาร, รักษาฟิลด์ Desktop ↔ Web ครบทุกฟิลด์, Viewpoint Fallback (`CameraPose`/`PinMeters`), จัดสรร `DisplayId` กลาง, Field-Level Merge + Clock Skew Guard, ป้องกัน Dual Auto-Sync (Cloud vs OneDrive), Server-Side Per-Issue RBAC + `is_suspended` + `009` trigger fix, Web 3D Camera/SectionBox + `ifcExpress`/`revit` Refs + Per-Model `OriginOffset` (`013`) + เตือน `CoordinateMode`, Web Draft/Publish & Delete Tombstone, Reset Watermark หลัง Backup Restore, R2 Content-Addressed Media + Compaction + Poison Package Quarantine, Relational Cloud Issues + Supabase Realtime (`014`) + Signed Media Auto-Retry และ Client Version/Schema Handshake (`R10`) | v21 | `BIMIssueManager-Setup-3.10.0.0.exe` |
| **v3.9.0.0** | **Direct 3-Way Cloud Sync (Revit ↔ Web Portal ↔ Navisworks)** ผ่าน Cloudflare R2 + Supabase พร้อม `includeSelf` hydration; เลือกโครงการ/อาคารจาก Cloud ด้วย `CloudProjectPickerControl` ใน Revit (`RevitCloudSyncDialog`) และ Navisworks (`SyncHubForm` แยกแท็บ Cloud Sync / OneDrive), เชื่อมแบบ Account-Bound โดยไม่ต้องวาง Pairing Code, Viewer (Pull-Only), เตือนสลับอาคารพร้อมรีเซ็ต Watermark และโหมดรอง `bimcloud://`; เพิ่ม `/api/cloud-sync/catalog` + ตรวจสิทธิ์โครงการร่วมกันใน ping/pull/presign/push และ Rich Hover Tooltips EN/TH | v21 | `BIMIssueManager-Setup-3.9.0.0.exe` |
| **v3.8.0.0** | **Unified Login Hub (Web + Navisworks + Revit) & Locked Owner Super Admins**: ระบบล็อกอินรวมศูนย์ด้วย Browser Device Code (`DesktopSignInForm`, `/auth/desktop`, Migration `006`) แชร์ Session เข้ารหัส Windows DPAPI ร่วมกันระหว่าง Navisworks และ Revit พร้อม Offline Grace 14 วัน, ปุ่มบัญชีบน Header + แถบ Cloud Account ใน Settings พร้อม Rich Tooltip EN/TH, โหมด A บังคับ Sign-In เฉพาะตอนเชื่อม/ซิงก์ Cloud Sync (Local SQLite/OneDrive ยังใช้ออฟไลน์ได้), รองรับ Email OTP + Google + Microsoft OAuth บน Web Portal, และล็อก 3 อีเมลผู้สร้างระบบไม่ให้ถูกลบหรือปลดสิทธิ์ครบทั้ง 4 ชั้น (`PostgreSQL Trigger`, `Server API`, `RBAC`, `Desktop`) | v21 | `BIMIssueManager-Setup-3.8.0.0.exe` |
| **v3.7.1.1** | **Cloud Sync Contiguous Watermark & Server-Side Auth/R2 Security Hardening**: แก้ `CloudSyncCoordinator` (`CloudPullWatermarkTracker`) ให้หยุดเลื่อน Watermark เมื่อมีแพ็กเกจนำเข้าล้มเหลวเพื่อให้ลองใหม่รอบถัดไปได้โดยไม่ข้ามข้อมูล; และปิดช่องโหว่ Web Portal API (`/api/cloud-sync/*`, `/api/cloud-models`, `/api/storage/signed-upload`) ด้วยการตรวจ Supabase JWT + สิทธิ์โครงการ, ผูก R2 `storageKey` + HMAC upload receipt + `HEAD` verification และบังคับ Fail Closed เมื่อ Supabase เขียนไม่สำเร็จ | v21 | `BIMIssueManager-Setup-3.7.1.1.exe` |
| **v3.7.1.0** | **Cloudflare R2 Presigned Cloud Sync (`.bimsync` & Daily `.ifc`) + Web Portal Option B UX**: อัปเกรด Navisworks (`CloudSyncClient` / `CloudSyncCoordinator`) และ Web Portal (`/api/cloud-sync/presign`) ให้รับ-ส่งไฟล์ `.bimsync` ขนาดใหญ่ (เช่น TOWER 5 C `10.7+ MB`) ตรงผ่าน Cloudflare R2 โดยไม่ติดเพดาน 4.5 MB ของ Serverless และไม่ทำให้ Database บวม; เพิ่ม Migration `005` + `/api/cloud-models` สำหรับอัปเดตโมเดล `.ifc` รายวันพร้อมโหลดลง IndexedDB อัตโนมัติ; และปรับ Web Portal UI ด้วยเมนูคลิกขวาการ์ด Issue, แถบกรองสถานะ 1 แถว, Dropdown แบบ `OutlinedSelect`, Stepper และไฮไลต์ Clash Side A/B ใน 3D | v21 | `BIMIssueManager-Setup-3.7.1.0.exe` |
| **v3.7.0.0** | **Direct Cloud Sync (Navisworks ↔ Web Portal / Supabase) & Web Modeler Workflow**: เพิ่มการซิงก์ตรงจาก Navisworks Desktop ขึ้น Cloud API (`CloudSyncClient` / `CloudSyncCoordinator` + Pairing Code `bimcloud://v1?...`) ส่งการแก้ไขจาก Navisworks อัตโนมัติ (หน่วง 4 วิ) และดึงอัปเดตสถานะ/รูป After/คอมเมนต์จาก Web Modeler ทุก 15 วิ ควบคู่ OneDrive ฝั่ง Revit; อัปเกรด Web Portal (`004_cloud_sync_tokens_and_realtime.sql`, `/api/cloud-sync/*` Dual-Mode, `CloudSyncPanel`, Quick Views, ตัวกรอง Assignee/Priority, แถบเปลี่ยนครบ 5 สถานะรวม `Closed` สำหรับ Modeler/Admin, ซูม 3D เมื่อคลิก `#ElementID`, วางรูป After ด้วย `Ctrl+V` และกระดิ่งแจ้งเตือนสด) | v21 | `BIMIssueManager-Setup-3.7.0.0.exe` |
| **v3.6.1.0** | **Activity Timeline Redesign (Option A+B, Shared Navisworks & Revit)**: เส้น Timeline แนวตั้ง (GDI+), จัดกลุ่มแยกตามวันที่, การ์ดติดป้ายหมวดสี (`COMMENT` / `STATUS` / `MEDIA` / `UPDATE` / `CREATED`) + แถบสีซ้าย, ไฮไลต์ `@Mention`, แคปซูลสถานะ `Old → New`, แสดงค่าเปลี่ยนจริงของฟิลด์เดี่ยว (`FieldChangePreviousValue` / `FieldChangeNewValue`), ชิปกรอง `All / Comments / Changes / Compact` + ยุบ Event ซ้ำ/Setup อัตโนมัติ, รวม `v3.6.0.1` และ `v3.6.0.2` | v21 | `BIMIssueManager-Setup-3.6.1.0.exe` |
| **v3.6.0.2** | **Revit Reply Button Clipping Fix**: เพิ่มความสูงแถบตอบกลับ (`replyHost`) ฝั่ง Revit เป็น `66px` และตั้งปุ่ม `+ Photo (After)` / `Send Reply` สูง `28px` เท่ากัน (`Padding(8,0,8,0)`, `MiddleCenter`, `UseMnemonic=false`) แก้ปัญหาขอบบนตัวอักษรขาดทั้ง EN และ TH | v21 | `BIMIssueManager-Setup-3.6.0.2.exe` |
| **v3.6.0.1** | **Navisworks Ribbon About Button**: ย้ายปุ่ม **About BIM Issue Manager** ออกจากเมนู `☰ Tools` ไปวางบนแท็บ Ribbon **`BIM Issue Manager` → กลุ่ม `Info`** พร้อมไอคอน UiTheme ขนาด 16×16 / 32×32 เปิดดูข้อมูลเวอร์ชัน สถานะฐานข้อมูล คู่มือ และ Changelog ได้ทันทีแม้ก่อนเปิด DockPane | v21 | `BIMIssueManager-Setup-3.6.0.1.exe` |
| **v3.6.0.0** | **Explicit Before / After Image Role Tagging (Option B)**: คอลัมน์ `ImageRole` (`Before`/`After`/None) บน **SQLite Schema v21**, Auto-tag รูปแรกเป็น `Before` / รูปถัดไปเป็น `After`, ป้ายสี `BEFORE` / `AFTER ✓` + ปุ่ม `Set Before` / `Set After` + ป้าย `Capture After` / `Attach After Photo` แบบ Smart Dynamic Label ทั้ง **Navisworks และ Revit**, `.bimsync` Role Sync (รองรับไฟล์เก่า), และการจับคู่ Before/After ตรงกันทุกปลายทาง (`Compare` / `Visual Report` / `Meeting Pack`) | v21 | `BIMIssueManager-Setup-3.6.0.0.exe` |
| **v3.5.0.0** | **BIM Meeting Pack Complete Overhaul (6 Upgrades)**: 1-Click Advance Next Meeting Rollover + Undo, Excel AutoFilter & Print-Ready PDF (`_xlnm.Print_Titles` + Page X of Y), Issue Scope Filter + 6-Sheet Picker + Priority/Watchers/Before-After Photos, Week-over-Week Delta + Native Excel Bar/Line KPI Chart (Sheet 6), Attendees Team Directory Sync + Role Dropdown (`Auto Dept`) + Rich Hover Tooltips, และ One-Click Bundle Export (LINE/Teams Action Digest + Split Excel ตาม Role/Department) | v20 | `BIMIssueManager-Setup-3.5.0.0.exe` |
| **v3.4.2.2** | **Settings User Identity Alignment Polish**: จัดสมดุลและแนวจัดวางกล่อง `USER IDENTITY` (Revit & Navisworks) ให้แถวสูงเท่ากัน 34px, Label 124px ซ้าย-ขวาสมมาตร, กึ่งกลางแนวตั้งครบ 6 ช่อง, กรอบ Dropdown ช่อง `Role` คมชัด และโทนช่อง Read-Only สม่ำเสมอ | v20 | `BIMIssueManager-Setup-3.4.2.2.exe` |
| **v3.4.2.1** | **Menu Hover Tooltip Rendering & UI Alignment Polish**: เปลี่ยน `MenuRichToolTipController` เป็น TopMost Non-Activating Popup เพื่อแก้ปัญหา Hover Tooltip ในเมนู `Tools` / `Import` / `Export` / Revit `Overflow` ไม่แสดงผล, ปรับความสูงปุ่ม `+ Add Preset` / `+ Add Member` เท่าช่องกรอก + Tooltip, แก้คำว่า `"issues"` บังตัวเลขกลาง Dashboard Donut Chart และจัดแนว `Description` / `Comments` / `Post` ชิดขอบเสมอกัน | v20 | `BIMIssueManager-Setup-3.4.2.1.exe` |
| **v3.4.2.0** | **Hover Tooltips, Notification Popover Option 4 & Role/Identity Governance**: เพิ่ม Hover Tooltip (EN/TH) ครบทุกเมนู Tools/Import/Export และ Revit Overflow, ปรับการ์ดแจ้งเตือนเป็น Option 4 (`Details ›` ขวาบน / Status Pill ล่างซ้าย / `Go to Issue ↗` ล่างขวา + แก้ตัดเวลา `1d a...`), ล็อก `Windows Account` + เพิ่มปุ่ม Admin `Unlink PC`, ปรับ `Role` เป็น Dropdown พร้อม `Department`/`Code` อัตโนมัติแบบ Read-Only ทั้ง Settings และ Team Directory, ตัด `Quick Preset` & `Renumber issues...`, และรวบแก้ Watcher/`@Mentions` จาก v3.4.1.1 | v20 | `BIMIssueManager-Setup-3.4.2.0.exe` |
| **v3.4.1.0** | **Hybrid Discipline Watchers (Mode C)**: เลือก Watchers เป็นแท็กสายงาน `[MEP]`, `[ST]`, `[AR]`, `[ALL-MEP]`, `[ADMINS]` หรือแตกเป็นรายคนได้ทั้ง Navisworks/Revit + กรอง Watchers ตามสายงานและ Watchers Picker ใน Revit `+ New Issue` | v20 | `BIMIssueManager-Setup-3.4.1.0.exe` |
| **v3.4.0.0** | **Weekly KPI Trend, Revit `+ New Issue`, Action Digest, `@Mentions` & Clash Auto-Assign Rules**: แท็บ Weekly KPI ใน Dashboard & Sheet 6 Meeting Pack, ปุ่ม `+ New Issue` ใน Revit, ส่งออก Action Digest / Split Excel รายทีม, `@Mention` Autocomplete + แท็บแจ้งเตือน และกฎ Auto-Assign Clash | v20 | `BIMIssueManager-Setup-3.4.0.0.exe` |
| **v3.3.0.0** | **Before/After Wipe Slider, Meeting Presentation Mode & Clash Auto-Verify**: เทียบภาพก่อน/หลังทั้งใน App และรายงาน HTML, แถบฉายประชุมลอยตัว และตรวจปิด Clash อัตโนมัติแบบ Batch | v20 | `BIMIssueManager-Setup-3.3.0.0.exe` |
| **v3.2.0.0 – v3.2.14.0** | **Team Directory, Team Admin & Governance, Activity Center & Bell Popover, Unified 3D Pushpinsdesigner, Full Import/Export Overhaul & Smart `.nwf` Auto-Save**: ทำเนียบทีมกลาง, ศูนย์กิจกรรม + กระดิ่งแจ้งเตือน, ออกแบบหมุด 3D, อัปเกรด Excel/BCF/Visual Report/Meeting Pack, Auto-Save `.nwf` และ Draft Recovery | v20 | `BIMIssueManager-Setup-3.2.*.exe` |
| **v3.1.0.0** | **Real-Name Actor Tracking & Cross-Peer History Sync**: ตั้งค่า Display Name ใน Settings, บันทึก `CreatedBy` / `UpdatedBy` / `ClosedBy` / `ClosedAtUtc` ลงฐานข้อมูล **Schema v20** (พร้อม Backfill อัตโนมัติ), ซิงก์ประวัติ `IssueHistory` ข้ามไฟล์ `.bimsync`, แสดงชื่อผู้สร้าง/ผู้ปิดใน Details + Search ทั้ง Navisworks และ Revit + เพิ่มปุ่ม `History...` ใน Revit | v20 | `BIMIssueManager-Setup-3.1.0.0.exe` / `BIMIssueManager-Revit-Setup-3.1.0.0.exe` |
| **v3.0.0.0** | **Major Navisworks ↔ Revit Cross-Discipline Workflow**: **Phase A: OneDrive Auto-Sync Channel (`.bimsync`)** + **Phase B: CameraPose (Meters), Revit Element Refs, Schema v19 & แถบ Revit Element IDs Row 0** + **Phase C–D: Revit Add-in (`BIMIssueManager.Revit` — Resolve & Reply), 3D Section Box Zoom, Host/Link Element Highlight, 3D Pushpins (`IDirectContext3DServer`), 1-Click Capture 3D View & Unified + Standalone Installers** | v19 | `BIMIssueManager-Setup-3.0.0.0.exe` / `BIMIssueManager-Revit-Setup-3.0.0.0.exe` |
| **v2.4.5.3** | ปรับคอลัมน์ตาราง **BIM Meeting Pack** (Tabs 1–3) เต็มชิดขอบขวา + เพิ่มคอลัมน์ลำดับ (`#`) ปุ่ม `+ Add Attendee` และปุ่ม `↑`/`↓` เลื่อนลำดับรันเลขใหม่อัตโนมัติ | v18 | `BIMIssueManager-Setup-2.4.5.3.exe` |
| **v2.4.5.2** | หน้าต่างดูรูปภาพ (**Double Click ดูรูป**) เพิ่มปุ่ม **`Manage Images` ชิดซ้าย + `Close` ชิดขวาสุด**, แถบปุ่มกระชับ + Responsive **`More ▾`** และสลับเข้าโหมดจัดการรูปภาพได้ทันที | v18 | `BIMIssueManager-Setup-2.4.5.2.exe` |
| **v2.4.5.1** | ปรับสถานะ **Issue `Open`** ให้เปลี่ยนสถานะ Clash ใน Navisworks เป็น **`Active` เท่านั้น** (`New` → `Active` อัตโนมัติเมื่อ Push/สร้าง/Import/Sync โดยยัง Pull `New`/`Active` → `Open` ได้ตามเดิม) | v18 | `BIMIssueManager-Setup-2.4.5.1.exe` |
| **v2.4.5.0** | ยกระดับ **BIM Meeting Pack (`.xlsx`)**: ดีไซน์รายงาน Navy Corporate & รูปแบบ `Place in cell`, เพิ่มอาคารจาก **Clash `.xml` โดยตรง** พร้อมป้องกันทับแถว Active, จัดการ/เลือกหลายบทบาทจาก **Roles Directory**, กู้คืนบรรทัด Purpose และเพิ่ม/ย้าย ↑↓/ลบวาระประชุมพร้อมรันเลขใหม่อัตโนมัติ | v18 | `BIMIssueManager-Setup-2.4.5.0.exe` |
| **v2.4.4.0** | เพิ่มเมนู **Filter ด้วยสาเหตุหลัก (`สาเหตุหลัก ▾` / `Root cause ▾`)** แบบ Multi-select (ค่ามาตรฐาน, ค่าพิมพ์เอง และไม่ระบุ), รองรับ Responsive Overflow เข้า `เพิ่มเติม ▾` และบันทึกใน `SavedFilterViews` | v18 | `BIMIssueManager-Setup-2.4.4.0.exe` |
| **v2.4.3.0** | แผงรายละเอียดแสดง Root cause เป็นข้อความ แก้สาเหตุจาก Edit รายตัว + ปรับ Responsive Priority+ Overflow ทั้ง 4 แถบ | v18 | `BIMIssueManager-Setup-2.4.3.0.exe` |
| **v2.4.2.0** | คลิกขวาที่การ์ดหรือตาราง Issue เพื่อแก้ไข ดูประวัติ จัดการรูป บันทึกหรือไปที่ Viewpoint และลบ Issue | v18 | `BIMIssueManager-Setup-2.4.2.0.exe` |
| **v2.4.1.0** | ปุ่ม ↗ เลือกแถว Clash หรือ Group ในหน้า Results และไปยัง Saved Viewpoint ของ Issue | v18 | `BIMIssueManager-Setup-2.4.1.0.exe` |
| **v2.4.0.0** | **Schema v18 Reliability, Deterministic Ownership & Operation Recovery**: กู้คืนไฟล์/เอกสารหลังแครช (`MediaJournal`, `StorageRecovery`, `DocumentRecovery`), ระบบเจ้าของโมเดล/ฐานข้อมูล (Move/Reconnect/Clone), Backup v2 & Sync v2 | v18 | `BIMIssueManager-Setup-2.4.0.0.exe` |
| **v2.3.0.0** | **5-Status ACC Workflow (`Pending` / `In Review`) + Clash Pull Resolved→Closed + Multi-Building BIM Meeting Pack (`.xlsx`)**: แผนผังสถานะใหม่, Snapshot & XML Clash Test Aggregator หลายอาคารในไฟล์เดียว | v17 | `BIMIssueManager-Setup-2.3.0.0.exe` |
| **v2.2.4.0** | เพิ่มเมนู **About (`เกี่ยวกับ BIM Issue Manager...`)** พร้อมหน้าต่างข้อมูลระบบ, อีเมลติดต่อผู้พัฒนา (`Best Ball`) และปุ่มเปิดคู่มือ PDF (TH/EN) + `Changelog` ได้ทันที | v16 | `BIMIssueManager-Setup-2.2.4.0.exe` |
| **v2.2.3.0** | ปรับปรุง **Clash Sync (`Pull` Safe Default)** พร้อมปุ่มเลือกเฉพาะ `Clash Resolved`, แถบเตือน `Push`, ป้องกัน Auto-Push ทับ `Resolved`, รองรับ Read-Only และแก้ `Save as Draft` ตกขอบ | v16 | `BIMIssueManager-Setup-2.2.3.0.exe` |
| **v2.2.2.0** | เพิ่มปุ่ม Quick-Action **`View ↗` / `ดู ↗`** มุมขวาล่างของรูป Thumbnail บน Card (คลิกไปยัง Viewpoint ได้ทันทีโดยไม่ทับ Due Date และซ่อนอัตโนมัติเมื่อไม่มี Viewpoint) | v16 | `BIMIssueManager-Setup-2.2.2.0.exe` |
| **v2.2.1.0** | ดึงข้อมูล **Type & Subtype** (`Hard Clash` / `Clearance` / `Duplicate` / `Custom`) ของ Clash Test มาเติมในหน้า New Issue from Clash และ Batch Clash Import อัตโนมัติ | v16 | `BIMIssueManager-Setup-2.2.1.0.exe` |
| **v2.2.0.0** | **Phase 4C-1**: Shared LAN Storage (`.bimissues`) + ระบบล็อกทีม (`.bimlock`) & โหมดอ่านอย่างเดียว (Read-Only) | v16 | `BIMIssueManager-Setup-2.2.0.0.exe` |
| **v2.1.0.0** | **Phase 4A + 4B + 4C-2**: `.bimsync` ซิงก์ข้ามเครื่อง + Merge UI, Saved Views & Batch Edit, Visual PDF/Print Report Builder | v15–v16 | `BIMIssueManager-Setup-2.1.0.0.exe` |
| **v2.0.0.0** | **Phase 3A + 3B**: Custom Fields (กำหนดฟิลด์เอง), Reference Attachments (แนบเอกสาร PDF/DWG/XLSX) | v14 | `BIMIssueManager-Setup-2.0.0.0.exe` |
| **v1.9.0.0** | **Phase 2A + 2B**: Private Draft / Publish, Watchers, Issue Type/Subtype, Start Date, Issue Templates | v13 | `BIMIssueManager-Setup-1.9.0.0.exe` |
| **v1.8.4.0** | **Phase 1 Settings Overhaul**: หน้า Settings 2 แท็บ ปรับสี Clash Side A/B, โหมด Hide/Dim Isolate และระยะ Pushpin | v12 | `BIMIssueManager-Setup-1.8.4.0.exe` |
| **v1.8.0.0 – v1.8.3.0** | Interactive Viewport Pin Tool (Set/Update/Clear Pin), แปล Clash/Pushpins TH-EN ครบ, SQLite Core 1.0.119 | v12 | `BIMIssueManager-Setup-1.8.*.exe` |
| **v1.7.0.0 – v1.7.6.0** | **Major UI**: 3D Pushpins, Clash Highlight/Isolate, Interactive Analytics Dashboard, 2 ภาษา ไทย/อังกฤษ + พ.ศ. | v12 | `BIMIssueManager-Setup-1.7.*.exe` |
| **v1.6.0.0** | Comment Thread, Root Cause Presets, Quick Status/Priority Pill Dropdowns | v11–v12 | `BIMIssueManager-Setup-1.6.0.0.exe` |
| **v1.1.0.0 – v1.5.0.0** | Batch Clash Import/Sync, Batch Viewpoint Import, Narrow Card View, Auto-Named Viewpoints | v10 | `BIMIssueManager-Setup-1.1–1.5.exe` |
| **v1.0.0.0** | Base MVP: DockPane, SQLite, Clash Context Issue, Viewpoints, Image Markup & Paint, Excel/BCF 2.1, Backup | v1–v10 | `BIMIssueManager-Setup-1.0.0.0.exe` |

---

## รายละเอียดแต่ละเวอร์ชัน

### **v4.1.0.2** (2026-12-20) — Cross-System Deduplication, Dead-Code Cleanup & Modular Code Splits

**English**

- **Single Source of Truth for Upload Limits & Custom Field Controls (`cloud-sync-shared.ts`, `media-presign/route.ts`, `mutate/route.ts`, `CloudSyncClient.cs`, `CustomFieldControlHelper.cs`, `IssueEditorForm.cs`, `RevitNewIssueForm.cs`)**: Standardized attachment size ceiling at **25 MB** across Web Portal, Desktop `CloudSyncClient.MaxDirectMediaDownloadBytes`, `IssueAttachmentService`, and EN/TH UI text; centralized `MAX_IMAGE_BYTES`, `MAX_ATTACHMENT_BYTES`, and `BLOCKED_ATTACHMENT_EXTENSIONS` in `cloud-sync-shared.ts`; and extracted shared `CustomFieldControlHelper` (linked into Revit) so unchecked `Checkbox` custom fields serialize as empty string on both Navisworks and Revit instead of `"false"` in Revit.
- **Dead-Code & Unused-Write Removal (`cloud-issues-store.ts`, `cloud-direct-store.ts`, `CloudSyncCoordinator.cs`, `CloudSyncClient.cs`)**: Stopped projecting snapshot commits into unread relational tables (`cloud_issues`, `cloud_issue_timeline`, `cloud_issue_media` — SQL tables kept intact), deleted unused `cloud-issues-relational.ts`, `gas-import.ts`, and `room-csv-export.ts`, and removed dead v3.x Cloud package pull/watermark helpers (`ProcessPulledPackageFile`, `CloudPullWatermarkTracker`, `ResolvePackageBytes`) while keeping v3.x quarantine recovery (`_quarantine` / `AnalyzePendingConflict`).
- **Surgical Structural Splits by Job (`IssueDatabase.Media.cs`, `IssueDatabase.Sync.cs`, `IssueManagerControl.Sync.cs`, `IssueManagerControl.ImportExport.cs`, `viewport-bounds.ts`)**: Split `IssueDatabase` (media/comments/saved views & sync/tombstones) and `IssueManagerControl` (sync/RBAC & Excel/BCF import/export) into focused `partial` files with matching Revit `.csproj` links, and extracted pure `worldElementBounds` / `computeRobustBounds` from `TrackAViewport.tsx` into `web-portal/src/lib/viewport-bounds.ts`.

**ภาษาไทย**

- **รวมศูนย์ค่าจำกัดไฟล์แนบและตัวช่วย Custom Field (`cloud-sync-shared.ts`, `media-presign/route.ts`, `mutate/route.ts`, `CloudSyncClient.cs`, `CustomFieldControlHelper.cs`, `IssueEditorForm.cs`, `RevitNewIssueForm.cs`)**: ปรับเพดานไฟล์แนบเป็น **25 MB** ตรงกันทั้ง Web Portal, `CloudSyncClient.MaxDirectMediaDownloadBytes`, `IssueAttachmentService` และข้อความ UI EN/TH; ย้าย `MAX_IMAGE_BYTES`, `MAX_ATTACHMENT_BYTES` และ `BLOCKED_ATTACHMENT_EXTENSIONS` มาที่ `cloud-sync-shared.ts`; และแยก `CustomFieldControlHelper` กลางให้ Navisworks & Revit ใช้ร่วมกัน (แก้ Checkbox ที่ไม่ติ๊กใน Revit บันทึก `"false"` แทนค่าว่าง)
- **ลบโค้ดตายและลดการเขียน DB ซ้ำซ้อน (`cloud-issues-store.ts`, `cloud-direct-store.ts`, `CloudSyncCoordinator.cs`, `CloudSyncClient.cs`)**: หยุดเขียนข้อมูลซ้ำลงตาราง `cloud_issues` / `cloud_issue_timeline` / `cloud_issue_media` ที่ไม่มีจุดอ่าน (คงตาราง SQL ไว้ครบ), ลบไฟล์ที่ไม่ได้ใช้ (`cloud-issues-relational.ts`, `gas-import.ts`, `room-csv-export.ts`) และตัดเมธอด v3.x ที่ตายแล้ว (`ProcessPulledPackageFile`, `CloudPullWatermarkTracker`, `ResolvePackageBytes`) โดยเก็บ `_quarantine` ไว้รองรับเครื่องที่อัปเกรดจาก v3.x
- **แยกไฟล์ใหญ่ตามหน้าที่ (`IssueDatabase.Media.cs`, `IssueDatabase.Sync.cs`, `IssueManagerControl.Sync.cs`, `IssueManagerControl.ImportExport.cs`, `viewport-bounds.ts`)**: แยก `partial class` ของ `IssueDatabase` (สื่อ/คอมเมนต์/ตัวกรอง และ Sync/Tombstones) พร้อมลิงก์ใน `Revit.csproj`, แยก `IssueManagerControl` (Sync/RBAC และ Excel/BCF Import/Export) และแยก `worldElementBounds` / `computeRobustBounds` ออกจาก `TrackAViewport.tsx` ไปที่ `web-portal/src/lib/viewport-bounds.ts`

### **v4.1.0.1** (2026-12-17) — Security, Cloud-Direct Sync Integrity & Full-Stack Audit Hardening

**English**

- **Web Portal Security, RLS & Cloud-Direct Media Fixes (`media-presign/route.ts`, `bimsync-parser.ts`, `cloud-direct-mutate.ts`, `mutate/route.ts`, `issues/media/route.ts`, `pull/route.ts`, `member-status/route.ts`, `web-pending-outbox.ts`, `017_lockdown_snapshot_rls_and_realtime_signal.sql`)**: Fixed Cloud-Direct attachment downloads by emitting `files/...` with guaranteed `.${ext}` and accepting legacy `attachments/` paths; eliminated display-name collision RBAC spoofing and stale-status `closedBy`/`closedAtUtc` corruption in `applyCloudDirectMutations`; locked down raw `cloud_building_issue_snapshots` and relational issue tables via Migration 017 while switching Realtime to revision-only `cloud_building_revision_signals` and restricting `/api/cloud-sync/pull` to Admins; synchronized `project_members.is_suspended` on global suspend; enforced real R2 `contentLength` size limits on commit + streamed media proxy responses; and preserved IndexedDB outbox edits on HTTP `401`.
- **Desktop Cloud Sync, Concurrency & Settings Safety (`IssueDatabase.cs`, `CloudDirectSyncEngine.cs`, `CloudDirectModels.cs`, `CloudSyncClient.cs`, `CloudSyncCoordinator.cs`, `AppSettingsService.cs`)**: Cleared local GUID tombstones during authoritative Cloud-Direct snapshot recovery to prevent infinite 403-delete crash loops; wrapped snapshot application in a single outer `BeginWrite()` lock with fresh `pendingIssueIds` re-read (preventing UI-edit clobbering and N+1 recovery cycles); propagated cleared custom fields, 3D pins, camera poses, and element refs; wired SQLite `QuarantinedCloudMutations` into `RetryQuarantinedPackages` (Navisworks & Revit) while removing 218 lines of dead v3.x Cloud package methods; replaced prefix check with `DesktopAuthSession.IsSamePortalOrigin` for media downloads; and added 3-way scalar `settings.xml` merging + skipped idle 10s watermark writes to stop Navisworks/Revit settings overwrites.
- **Navisworks/Revit UI Parity, Installer & Repo Hygiene (`RevitCoordinateMath.cs`, `IssueManagerControl.cs`, `IssueManagerControl.BackupRestore.cs`, `RevitNewIssueForm.cs`, `RevitIssueManagerControl.cs`, `BIMIssueManagerSetup.cs`, `ci.yml`)**: Enforced shared `CanContributeToIssue` RBAC across Navisworks Images, Comments, and Attachments (blocking non-participants and unblocking Watchers on Attachments); preserved hidden custom field values and added `CustomFieldType.Number` validation in `RevitNewIssueForm`; guarded Backup/Restore `finally`/`catch` blocks against disposed-control crashes; cached `null` thumbnails for imageless Revit cards; added retry loops + registry-first cleanup in uninstallers; fixed CI `git diff --check` range and portable AI hook commands; and removed stray temp/bytecode/dead files.

**ภาษาไทย**

- **แก้ความปลอดภัย, RLS และ Cloud-Direct ฝั่ง Web Portal (`media-presign/route.ts`, `bimsync-parser.ts`, `cloud-direct-mutate.ts`, `mutate/route.ts`, `issues/media/route.ts`, `pull/route.ts`, `member-status/route.ts`, `web-pending-outbox.ts`, `017_lockdown_snapshot_rls_and_realtime_signal.sql`)**: แก้ไฟล์แนบ Cloud-Direct ดาวน์โหลดไม่ได้ (เปลี่ยน path เป็น `files/...` พร้อมต่อส่วนขยายไฟล์ และรองรับ `attachments/` เดิม); ปิดช่องโหว่สวมรอยสิทธิ์จากชื่อแสดงผลซ้ำและกันแพตช์สถานะเก่าทับ `closedBy`/`closedAtUtc`; ถอนสิทธิ์อ่านตรงตาราง snapshot/relational ด้วย Migration 017 แล้วย้าย Realtime ไปใช้ตารางสัญญาณ `cloud_building_revision_signals` + จำกัด `/api/cloud-sync/pull` เฉพาะ Admin; อัปเดต `project_members.is_suspended` ทันทีเมื่อ Global Suspend; ตรวจ `contentLength` จริงบน R2 พร้อม stream media proxy; และเก็บงานใน IndexedDB Outbox เมื่อเจอ HTTP `401`
- **แก้ความเสถียร Desktop Cloud Sync, Concurrency & Settings (`IssueDatabase.cs`, `CloudDirectSyncEngine.cs`, `CloudDirectModels.cs`, `CloudSyncClient.cs`, `CloudSyncCoordinator.cs`, `AppSettingsService.cs`)**: ล้าง Tombstone เดิมตอนกู้คืนประเด็นจาก Snapshot หลังโดน 403 Delete กันค้างวนลูป; ครอบการเขียน Snapshot ด้วย `_database.BeginWrite()` ชั้นเดียวพร้อมอ่าน `pendingIssueIds` ใหม่กันทับงานที่เพิ่ง Save; ส่งต่อการล้างค่า Custom Fields, หมุด 3D, มุมกล้อง และ Element Refs ข้ามเครื่องได้จริง; เชื่อมคิว `QuarantinedCloudMutations` เข้าปุ่มลองซิงก์ใหม่ทั้ง Navisworks/Revit พร้อมลบโค้ด v3.x ที่ตายแล้ว; ใช้ `DesktopAuthSession.IsSamePortalOrigin` กัน Token หลุดข้ามโดเมน; และเพิ่ม 3-way merge ค่าตั้งค่าใน `settings.xml` + งดเขียนซ้ำเมื่อรอบ Poll ไม่มีความเปลี่ยนแปลง
- **ปรับ Parity ฝั่ง Navisworks/Revit, ตัวติดตั้ง & ความสะอาดของ Repo (`RevitCoordinateMath.cs`, `IssueManagerControl.cs`, `IssueManagerControl.BackupRestore.cs`, `RevitNewIssueForm.cs`, `RevitIssueManagerControl.cs`, `BIMIssueManagerSetup.cs`, `ci.yml`)**: ใช้กฎ `CanContributeToIssue` ร่วมกันทั้งรูปภาพ คอมเมนต์ และไฟล์แนบใน Navisworks (กันคนนอกและปลดล็อกไฟล์แนบให้ Watcher); รักษาค่า Custom Fields ที่ซ่อนไว้และเพิ่มตรวจชนิดตัวเลขใน `RevitNewIssueForm`; กัน Crash ตอนปิด Navisworks ระหว่าง Backup/Restore; แคชค่าว่าง Thumbnail การ์ด Revit; เพิ่ม retry ลบโฟลเดอร์และลบ Registry ก่อนในตัวถอนการติดตั้ง; แก้คำสั่ง `git diff --check` ใน CI และลบไฟล์ชั่วคราว/โค้ดตายออกจาก repo

### **v4.1.0.0** (2026-12-13) — Cloud-Direct Sync Hardening (Schema v24), Durable Web Outbox, Safe Delete, Backup Sync Recovery & CI

**English**

- **Cloud-Direct Sync Reliability & SQLite Schema v23–v24 (`IssueDatabase.CloudSync.cs`, `CloudDirectSyncEngine.cs`, `CloudSyncCoordinator.cs`, `/api/cloud-sync/mutate`)**: Scoped `PendingCloudMutations` by `(ProjectId, BuildingId)` with `Pending`/`InFlight`, `InFlightBatchId`, `MutationVersion`, and `AsyncLocal` suppression; separated `LastPushedRevision` from `LastRevision` (`LastAppliedRevision`); blocked cross-building auto-upload on binding switch (`R01`); protected `CustomFields` updates for non-admins; chunked Desktop pushes (`200 issues / 8 MB` byte-split) with server `batchId` deduplication and bounded parallel R2 verification; added persistent `QuarantinedCloudMutations` recovery queue (with Requeue/Discard) and `PendingMediaDownloads` retry queue (`R05–R06`); switched media hashing to streaming SHA-256 with delta-only presign (`R09`/`N06`); and hydrated remote comments/media onto pending local issues (`N04`).
- **Backup Restore & Clone Sync Recovery (`IssueBackupService.cs`, `IssueDatabase.CloudSync.cs`, `IssueManagerControl.BackupRestore.cs`)**: Automatically reset `CloudSyncState` revisions and cleared stale `PendingCloudMutations`, `QuarantinedCloudMutations`, and `PendingMediaDownloads` on staged Restore databases before swap (preserving `(ProjectId, BuildingId)` origin for `R01` cross-building safety), updated EN/TH restore messages, and cleared all Cloud sync state/queues on `CloneForModel`.
- **Web Portal Safe IFC Delete, Durable IndexedDB Outbox & 3D/RBAC Upgrades (`cloud-model-delete.ts`, `web-pending-outbox.ts`, `PortalProvider.tsx`, `PortalTopbar.tsx`)**: Verified `DELETE /api/cloud-models` and `persistBuildingToCloud` results with model/grid/3D scene rollback on failure (`R07`); added durable IndexedDB pending edit outbox (`bim-web-pending-outbox`) with automatic reload hydration, reconnect retry, `beforeunload` unsaved warning, and bilingual topbar queue pill + manual retry (`R08`); restricted `Closed` issue visibility to Admins across API, media guard, reports, and UI; and added 4-sided 3D CAD grid datum with dimensions plus Before/After zoom and sidebar polish.
- **Automated CI & Modularization (`ci.yml`, `Verify-All.ps1`, `cloud-direct.test.mjs`)**: Added GitHub Actions CI (`web-portal-ci`), cross-repo version/schema parity checks, local full-stack `scripts/Verify-All.ps1`, and partial class splits (`IssueDatabase.CloudSync.cs`, `IssueManagerControl.BackupRestore.cs`).

**ภาษาไทย**

- **เสริมความเสถียร Cloud-Direct Sync & SQLite Schema v23–v24 (`IssueDatabase.CloudSync.cs`, `CloudDirectSyncEngine.cs`, `CloudSyncCoordinator.cs`, `/api/cloud-sync/mutate`)**: ผูกคิว `PendingCloudMutations` กับ `(ProjectId, BuildingId)` พร้อมสถานะ `Pending`/`InFlight`, `MutationVersion` และ `AsyncLocal`; แยก Cursor `LastPushedRevision` กับ `LastRevision`; ป้องกันส่งประเด็นข้ามอาคารเมื่อสลับ Binding (`R01`); ปกป้อง `CustomFields` จากสิทธิ์ที่ไม่ใช่ Admin; แบ่ง Batch สูงสุด `200 รายการ / 8 MB` คู่กับ `batchId` Idempotency และตรวจ R2 แบบขนาน; เพิ่มคิวกักกัน HTTP 403 `QuarantinedCloudMutations` และคิวโหลดสื่อซ้ำ `PendingMediaDownloads`; ใช้ Streaming SHA-256 + Presign เฉพาะรูปใหม่; และดึงคอมเมนต์/สื่อจากทีมเข้าประเด็นที่มีแก้ไขค้างอยู่ (`N04`)
- **ล้างสถานะ Sync ค้างเมื่อ Restore และ Clone โมเดล (`IssueBackupService.cs`, `IssueManagerControl.BackupRestore.cs`)**: รีเซ็ต Revision ใน `CloudSyncState` และล้างคิว `PendingCloudMutations` / `QuarantinedCloudMutations` / `PendingMediaDownloads` ในไฟล์ Restore ก่อนสลับฐานข้อมูล (โดยคง `(ProjectId, BuildingId)` ไว้กันข้ามอาคาร), แจ้งผล 2 ภาษาหลัง Restore, และล้างสถานะ/คิว Cloud Sync ทั้งหมดเมื่อ `CloneForModel`
- **Web Portal ลบโมเดลอย่างปลอดภัย & Outbox ถาวรบน IndexedDB (`cloud-model-delete.ts`, `web-pending-outbox.ts`, `PortalProvider.tsx`, `PortalTopbar.tsx`)**: ตรวจผล `DELETE /api/cloud-models` และคงโมเดล/กริด/ฉาก 3D เดิมไว้เมื่อ Cloud ล้มเหลว (`R07`); บันทึกคิวแก้ไขประเด็นลง IndexedDB (`bim-web-pending-outbox`) พร้อมกู้คืนหลังรีโหลด, ส่งซ้ำเมื่อต่อเน็ต, เตือน `beforeunload` และแสดงปุ่มคิวรอส่ง + ส่งซ้ำบน Topbar (`R08`); จำกัดการมองเห็นประเด็น `Closed` เฉพาะ Admin ครบทั้ง API/สื่อ/รายงาน/UI; และเพิ่มกริด 3D CAD 4 ด้านพร้อมระยะ
- **CI อัตโนมัติ & แยกโมดูล (`ci.yml`, `Verify-All.ps1`, `cloud-direct.test.mjs`)**: เพิ่ม GitHub Actions CI, เทสต์ตรวจ Parity ของเวอร์ชันและ Schema ข้ามโปรเจกต์, สคริปต์ `Verify-All.ps1` และแยก `IssueDatabase.CloudSync.cs` กับ `IssueManagerControl.BackupRestore.cs`

### **v4.0.1.0** (2026-12-10) — Revit Dockable Pane Overhaul & Unified Desktop Design System

**English**

- **Revit 2-Row Responsive Split Header (`RevitIssueManagerControl.Layout.cs`, `UiTheme.cs`)**: Replaced fixed-X header coordinates with a non-overlapping 2-row header (`34px` dark brand/bell/account/language row + `26px` light model/coordinate/sync row) powered by pure `DockHeaderLayoutMath` and `PillLabel.NaturalWidth`, automatically compacting account names to initials below `340px` and adding full-filename Rich Hover Tooltips (`Tip.Revit.DocName`).
- **Unified `+ New | ▾` Split-Button & Shared Templates (`RevitCoordinateBridge.cs`, `RevitIssueManagerControl.cs`, `Domain/Issue.cs`)**: Added Smart 1-Click creation (`FromSelection` when elements selected, `PickObject(PointOnElement)` 3D pin pick when idle in 3D view) plus `▾` dropdown (`Pick 3D pin on model & create`, `Create from selected elements`, `Open form directly`, `New from template ▸`, and `Manage templates...`) sharing `IssueTemplateService` & `TemplateManagerForm` via `IssuePriorityDisplay.TryParseFlexible`.
- **`RevitNewIssueForm` Full Navisworks Parity (`Revit/Presentation/RevitNewIssueForm.cs`)**: Fixed raw `Action.Cancel` → `Common.Cancel`, updated sync footer hint + bilingual Rich Tooltips across all buttons, and added `Status` (with RBAC), cascading `Issue Type → Subtype`, `Root Cause`, `Start Date / Due Date`, `Custom Fields` tab, multi-photo `+ Photo` + shared `IssueImageDrawingForm` Markup canvas, `Reference Attachments` with full Cancel rollback, and `IssueDraftStore` auto-save recovery.
- **Unified Desktop Design System (`design-system/desktop/`, `AGENTS.md`, `GEMINI.md`)**: Codified shared WinForms tokens, 5-tier control heights, 4-tier responsive breakpoints, and host layouts for Navisworks, Revit, and Dialogs.

**ภาษาไทย**

- **แถบหัวข้อ Revit 2 ชั้นแบบ Responsive ไม่ทับซ้อน (`RevitIssueManagerControl.Layout.cs`, `UiTheme.cs`)**: เปลี่ยนจากพิกัดคงที่เป็น Header 2 ชั้น (`34px` แถบแบรนด์/กระดิ่ง/บัญชี/ภาษา + `26px` แถบชื่อโมเดล/โหมดพิกัด/สถานะซิงก์) คำนวณตำแหน่งผ่าน `DockHeaderLayoutMath` และ `PillLabel.NaturalWidth` รองรับหน้าต่างแคบ `280–580px` พร้อมย่อชื่อผู้ใช้เป็นอักษรย่ออัตโนมัติและเพิ่ม Tooltip ชื่อไฟล์เต็ม (`Tip.Revit.DocName`)
- **รวมวิธีสร้างประเด็นในปุ่ม `+ สร้างใหม่ | ▾` Split-Button & เทมเพลตกลาง (`RevitCoordinateBridge.cs`, `RevitIssueManagerControl.cs`, `Domain/Issue.cs`)**: กดซ้ายเพื่อสร้างอัจฉริยะ (ดึงชิ้นงานที่เลือก หรือปักหมุด 3D บนผิวโมเดลอัตโนมัติ) และกด `▾` เพื่อเลือกโหมดปักหมุด 3D, ชิ้นงานที่เลือก, กรอกฟอร์มตรง, สร้างจากเทมเพลต ▸ และจัดการเทมเพลต... ร่วมกับ Navisworks
- **อัปเกรดหน้าต่าง `RevitNewIssueForm` ครบระดับ Navisworks (Option A)**: แก้ปุ่ม `Action.Cancel` → `ยกเลิก`, อัปเดตข้อความ Footer & Rich Hover Tooltips 2 ภาษาครบทุกปุ่ม, เพิ่ม `Status` (ตรวจสิทธิ์ RBAC), `Type → Subtype`, `Root Cause`, `Start / Due Date`, แท็บ `Custom Fields`, เพิ่มรูป/วาด Markup ด้วย `IssueImageDrawingForm`, ช่องแนบไฟล์ `Attachments` (กด Cancel ย้อนกลับหมด) และกู้คืนร่างอัตโนมัติ `IssueDraftStore`
- **สร้างมาตรฐาน Desktop Design System กลาง (`design-system/desktop/`, `AGENTS.md`, `GEMINI.md`)**: รวมสเปก Token, ความสูง 5 ระดับ, Breakpoint 4 ช่วง และโครงสร้างหน้าจอของทั้ง Navisworks, Revit และ Dialogs ไว้ที่เดียว

### **v4.0.0.1** (2026-12-08) — Navisworks Cloud-Direct Status Bar Fix, Revit Manual Badge & Legacy Conflict Cleanup

**English**

- **Navisworks Status Bar Cloud-Direct Priority & Rich Hover Tooltips (`IssueManagerControl.cs`, `IssueManagerControl.Layout.cs`, `StringsEn.cs`, `StringsTh.cs`)**: Updated `UpdateSyncStatusBadge()` and `StatusSyncLabel_Click()` so `_statusSyncLabel` surfaces live Cloud-Direct status (`Cloud · tag · rev #N`, `Cloud Syncing...`, `Offline · N pending`, `Cloud Error`, `Cloud · Manual`) with owner-drawn EN/TH Rich Hover Tooltips (`ShowSyncStatusBadgeToolTip`) instead of displaying a stale inactive OneDrive `Offline` label.
- **Revit Cloud Manual Mode Badge (`RevitIssueManagerControl.cs`)**: Handled `ChannelAutoSyncStatus.Disabled` explicitly with `Cloud · Manual` (`CloudSync.StatusBarManual`) instead of falling back to `Cloud Offline`.
- **Automatic v3.x Legacy Conflict Cleanup (`CloudSyncCoordinator.cs`, `CloudDirectSyncTests.cs`)**: Cleared stale retained v3.x `.bimsync` + `.basis` files automatically when `CloudSyncCoordinator` starts with existing Cloud-Direct sync state (`revision > 0`) or completes a Cloud-Direct snapshot sync, removing lingering `Cloud conflicts` badges from pre-v4.0 packages.

**ภาษาไทย**

- **แก้ไขแถบสถานะด้านล่างใน Navisworks & Rich Hover Tooltips (`IssueManagerControl.cs`, `IssueManagerControl.Layout.cs`, `StringsEn.cs`, `StringsTh.cs`)**: ปรับ `UpdateSyncStatusBadge()` และ `StatusSyncLabel_Click()` ให้แสดงสถานะ **Cloud-Direct** เป็นหลักเมื่อเชื่อม Cloud Sync อยู่ (`Cloud · rev #N`, `กำลังซิงก์ Cloud...`, `ออฟไลน์ · รอส่ง N รายการ`, `Cloud ผิดพลาด`, `Cloud · ซิงก์เอง`) พร้อม Rich Hover Tooltip สองภาษาแทนคำว่า `○ ออฟไลน์` ของ OneDrive เดิม
- **เพิ่มป้ายสถานะ Manual Mode ฝั่ง Revit (`RevitIssueManagerControl.cs`)**: รองรับ `ChannelAutoSyncStatus.Disabled` ด้วยข้อความ `Cloud · ซิงก์เอง` (`CloudSync.StatusBarManual`) แทน `Cloud ออฟไลน์`
- **ล้างไฟล์ขัดแย้ง `.bimsync` ค้างจาก v3.x อัตโนมัติ (`CloudSyncCoordinator.cs`, `CloudDirectSyncTests.cs`)**: ลบไฟล์ `.bimsync` + `.basis` เก่าในโฟลเดอร์ Conflict อัตโนมัติเมื่อเปิดโปรเจกต์ที่มี Cloud-Direct `revision > 0` หรือซิงก์ Snapshot v4.0 สำเร็จ เพื่อให้ป้าย `⚠ ข้อมูลขัดแย้ง Cloud` เก่าหายไปทันที

### **v4.0.0.0** (2026-12-08) — Cloud-Direct API & SQLite Schema v22 Read/Offline Cache + Outbox

**English**

- **Cloud-Direct REST API & Field-Level Merge (`cloud-direct-mutate.ts`, `cloud-direct-store.ts`, `/api/cloud-sync/snapshot`, `/api/cloud-sync/mutate`, `/api/cloud-sync/media-presign`)**: Replaced Cloud `.bimsync` archive relay with authenticated field-level JSON mutations and incremental snapshot hydration (`?sinceRevision=`) backed atomically by `cloud_building_issue_snapshots`, `fn_commit_building_issue_snapshot`, R7 per-issue RBAC, relational Supabase Realtime projection, and content-addressed Cloudflare R2 media uploads (`issue_media` signed HMAC receipts + redirect-safe signed downloads).
- **SQLite Schema v22 Read/Offline Cache & Transactional Outbox (`IssueDatabase.cs`, `IssueDatabaseMigrator.cs`, `CloudDirectSyncEngine.cs`, `CloudSyncCoordinator.cs`)**: Added `CloudSyncState` and `PendingCloudMutations` tables (`MigrateVersion21To22`); local issue edits, spatial metadata changes, comments, images, attachments, and deletions coalesce automatically per issue (`800ms` online push debounce / `10s` snapshot poll) and queue offline safely until reconnected, while initial syncs preserve local-only issues, `RevitUniqueId`, and Navisworks `.nwf` `ViewpointReference` links and manual `.bimsync` / OneDrive workflows remain intact.
- **Navisworks / Revit Status Badges, Bilingual Rich Tooltips & Client Handshake (`IssueManagerControl.cs`, `SyncHubForm.cs`, `RevitIssueManagerControl.cs`, `StringsEn.cs`, `StringsTh.cs`, `cloud-client-handshake.ts`)**: Surfaced `Cloud Direct · rev #N` and `Offline · N pending` indicators with updated EN/TH `Tip.CloudDirectStatus` Rich Hover Tooltips and bumped handshake defaults to `4.0.0.0` / Schema `v22`.

**ภาษาไทย**

- **Cloud-Direct REST API & Field-Level Merge (`cloud-direct-mutate.ts`, `cloud-direct-store.ts`, `/api/cloud-sync/snapshot`, `/api/cloud-sync/mutate`, `/api/cloud-sync/media-presign`)**: เปลี่ยน Cloud Sync จากการส่งแพ็กเกจ `.bimsync` เป็นการอ่าน Snapshot แบบ `?sinceRevision=` และยิงแก้ข้อมูลรายฟิลด์ตรงขึ้นเซิร์ฟเวอร์ (ผ่านสิทธิ์ DPAPI Bearer + ตรวจ R7 RBAC ฝั่งเซิร์ฟเวอร์ + `fn_commit_building_issue_snapshot` CAS + Supabase Realtime) พร้อม Presigned R2 Upload/Download แบบอ้างอิงตาม SHA-256 (ลดโอกาส Conflict แบบแพ็กเกจเมื่อต่างคนแก้คนละฟิลด์)
- **SQLite Schema v22 Read/Offline Cache & คิว Outbox อัตโนมัติ (`IssueDatabase.cs`, `IssueDatabaseMigrator.cs`, `CloudDirectSyncEngine.cs`, `CloudSyncCoordinator.cs`)**: เพิ่มตาราง `CloudSyncState` และ `PendingCloudMutations` (`MigrateVersion21To22`) ให้แก้ไขในเครื่องได้ตลอดเวลาแม้ตอนออฟไลน์ ระบบรวมการแก้ซ้ำเป็น Patch รายฟิลด์แล้วส่งขึ้น Cloud ทันทีเมื่อต่อเน็ต (`800ms` debounce / ดึงอัปเดตทุก `10s`) โดยยังรักษาข้อมูลเดิมตอนอัปเกรด, `RevitUniqueId` และ `ViewpointReference` ใน `.nwf` รวมถึงคงเมนู Manual `.bimsync` และ OneDrive ไว้เหมือนเดิม
- **แถบสถานะ, Hover Tooltip สองภาษา & Client Handshake (`IssueManagerControl.cs`, `SyncHubForm.cs`, `RevitIssueManagerControl.cs`, `StringsEn.cs`, `StringsTh.cs`, `cloud-client-handshake.ts`)**: แสดงสถานะ `Cloud Direct · rev #N` และ `ออฟไลน์ · รอส่ง N รายการ` พร้อม Rich Tooltip (`Tip.CloudDirectStatus` EN/TH) และปรับ Handshake เป็น `4.0.0.0` / Schema `v22`

### **v3.11.0.5** (2026-12-08) — Wave 4 Desktop Navisworks/Revit Parity, Security & Installer Packaging

**English**

- **Navisworks RBAC Parity & Cloud Viewer Pull-Only Guard (`RevitCoordinateMath.cs`, `SyncTransportPolicy.cs`, `IssueManagerControl.cs`, `IssueEditorForm.cs`, `BatchEditForm.cs`)**: Added shared `CanEditIssueMetadata`, `CanChangeIssueVisibility`, `IsIssueDraftCreator`, team-directory-aware `CanChangeStatusInNavisworks`, and `SyncTransportPolicy.IsCloudBindingPullOnly`; blocked Watcher self-escalation via inline grid `Assignee`/metadata edits, Priority pills, context menus, single/batch edits, and unauthorized Draft publishing; and enforced read-only Pull-Only guards when bound as Cloud `Watcher` across both Navisworks and Revit.
- **Revit Cloud Coordinates, Full Draft Lifecycle & Event/Pushpin Hardening (`RevitIssueManagerControl.cs`, `RevitNewIssueForm.cs`, `BIMIssueManagerRevitApp.cs`, `RevitAsyncCommandQueue.cs`, `RevitCoordinateBridge.cs`, `RevitElementLocator.cs`)**: Synchronized `_bridge.ActiveCoordinateMode` from Cloud bindings on connect/pull/disconnect; added Draft pill, `Publish`, `Edit...` (`RevitNewIssueForm` edit mode), `Delete`, and card context menu with bilingual `UiTheme` Rich Hover Tooltips; switched document detach to succeeded `DocumentClosed` plus handled `DocumentSaved`/`DocumentSavedAs`; protected `ExternalEvent.Create` / `_pendingPushpinUpdate` queue draining against off-context exceptions; and prioritized `RevitUniqueId` across host and linked Revit documents before integer `ElementId` fallback.
- **Archive Bounds, Excel Sanitization, Batch Import Safety, DB Lock Retry & Separate Uninstall (`IssueSyncService.cs`, `IssueExcelService.cs`, `BatchClashImportForm.cs`, `BatchViewpointImportForm.cs`, `IssueDatabase.cs`, `BIMIssueManagerSetup.cs`)**: Bounded `.bimsync` and `.xlsx` decompressed stream sizes (`InvalidDataException` on spoofed/oversized streams with partial-file cleanup); sanitized XML 1.0 control characters during Excel export; replaced unsafe `Application.DoEvents()` loops with close-locked control refreshes during batch clash/viewpoint import; added bounded retry to `IssueDatabase.OpenOperationLockWithRetry`; and added `--no-revit` + `--install-path` to the Navisworks ARP `UninstallString`.

**ภาษาไทย**

- **ล็อกสิทธิ์ RBAC ฝั่ง Navisworks & บังคับโหมด Cloud Viewer Pull-Only (`RevitCoordinateMath.cs`, `SyncTransportPolicy.cs`, `IssueManagerControl.cs`, `IssueEditorForm.cs`, `BatchEditForm.cs`)**: เพิ่มตัวตรวจกลาง `CanEditIssueMetadata`, `CanChangeIssueVisibility`, `IsIssueDraftCreator` และ `SyncTransportPolicy.IsCloudBindingPullOnly`; ป้องกันสมาชิก `Watcher` แก้ `Assignee` เพื่อเพิ่มสิทธิ์ตัวเองทั้งในตาราง Grid, ปุ่ม Priority, เมนูคลิกขวา, `IssueEditorForm`, `BatchEditForm` และการกด Publish Draft ของคนอื่น พร้อมล็อกการแก้ไขทั้งหมดเมื่อเชื่อมต่อ Cloud ด้วยบทบาท `Watcher` (Pull-Only) ทั้ง Navisworks และ Revit
- **ซิงก์พิกัด Revit Cloud, จัดการ Draft ครบวงจร & เสริมเสถียรภาพ Event/Pushpin (`RevitIssueManagerControl.cs`, `RevitNewIssueForm.cs`, `BIMIssueManagerRevitApp.cs`, `RevitAsyncCommandQueue.cs`, `RevitCoordinateBridge.cs`, `RevitElementLocator.cs`)**: อัปเดต `_bridge.ActiveCoordinateMode` ตามอาคาร Cloud Sync อัตโนมัติ; เพิ่มป้าย `Draft`, ปุ่ม `Publish`, `Edit...` (`RevitNewIssueForm` โหมดแก้ไข), `Delete` และเมนูคลิกขวาการ์ดพร้อม Hover Tooltip EN/TH ครบชุด; ย้ายการถอดฐานข้อมูลจาก `DocumentClosing` ไป `DocumentClosed` และรองรับ `DocumentSaved`/`DocumentSavedAs`; ป้องกัน `ExternalEvent` / `_pendingPushpinUpdate` ค้างเมื่ออยู่นอก API Context; และค้นหาด้วย `RevitUniqueId` ทั้ง Host/Link ก่อนตกกลับไปใช้เลข `ElementId`
- **กัน ZIP Bomb, ล้าง Control Char ใน Excel, กัน Batch Import ค้าง & แยก Uninstall (`IssueSyncService.cs`, `IssueExcelService.cs`, `BatchClashImportForm.cs`, `BatchViewpointImportForm.cs`, `IssueDatabase.cs`, `BIMIssueManagerSetup.cs`)**: จำกัดขนาดข้อมูลจริงขณะแตกไฟล์ `.bimsync` และ `.xlsx` พร้อมลบไฟล์ไม่สมบูรณ์ทิ้ง; กรองอักขระควบคุม XML 1.0 ในเซลล์ Excel ตอน Export; ยกเลิก `Application.DoEvents()` และล็อกปิดหน้าต่างระหว่าง Batch Import; เพิ่ม Retry เมื่อไฟล์ `.operation` ของ SQLite ถูกล็อกชั่วคราว; และใส่ธง `--no-revit` + `--install-path` ให้ UninstallString ของ Navisworks เพื่อไม่ให้ลบ Revit Add-in ไปด้วย

### **v3.11.0.4** (2026-12-08) — Wave 3 Web Frontend, 3D Engine Memory/Context & Draft Isolation

**English**

- **Clock-Skew-Safe Push Eviction & Metadata Queue Parity (`web-portal`)**: Extended `debounced-issue-push.ts` and `PortalProvider.tsx` with `markPendingEditAccepted` (adopting server `canonicalDisplayIds` and recording base revision/package ID) and `shouldEvictAcceptedPendingEdit` (evicting accepted edits via projected timeline entry inclusion regardless of future client clock skew); expanded `mergeQueuedIssueMetadata` to copy all 18 editable metadata fields while preserving strict idempotence; and updated `BuildingWorkspaceProvider.tsx` media/comment handlers (`handleAttachAfter`, `handleSetImageRole`, `handleDeleteImage`, `handlePostComment`) to read from `getIssueForEdit`.
- **Unpublished Draft Isolation, Workspace Closure & Close Audit Consistency (`web-portal`)**: Added `canViewIssueOnWeb` in `issue-permissions.ts` and enforced unpublished draft (`isPublished === false`) isolation across `/api/issues`, `PortalProvider.tsx`, `Building3dWorkspace.tsx`, `team-notifications.ts`, `report-filter.ts`, and `ClearanceReportPanel.tsx`; fixed stale `dispatchViewportCommand` / `setSelectedIssueId` closures in `BuildingWorkspaceProvider.tsx`; and synchronized `closedBy`/`closedAtUtc` timestamps via `resolveClosedAuditPatch` in `issue-edit.ts`, `handleChangeIssueStatus`, and `issue-snapshot-merge.ts`.
- **3D VRAM Disposal, WebGL Context Recovery & O(1) IFC Streaming (`TrackAViewport.tsx`)**: Protected shared scene materials (`ghostMat`, `highlightMat`, `clashSideAMat`, `clashSideBMat`) from accidental disposal while disposing per-mesh `origMaterial`, geometries, measure lines, grids, sprites, and root groups; added `webglcontextlost`/`webglcontextrestored` handling (unbinding cleanly before intentional unmount `forceContextLoss()`) with an English/Thai reload overlay; replaced $O(N^2)$ `extractedIndex.some(...)` scanning with an `indexByExpressId` `Map`; and reset `sceneAnchorRef` when all models are removed or a single model is replaced.

**ภาษาไทย**

- **ป้องกัน Pending Edit ค้างข้าม Poll & รักษาข้อมูลค้างครบทุกฟิลด์ (`web-portal`)**: เพิ่ม `markPendingEditAccepted` (อัปเดต `canonicalDisplayIds` และเก็บ base revision/package ID) และ `shouldEvictAcceptedPendingEdit` (เช็คจาก Timeline ID ที่ขึ้นเซิร์ฟเวอร์แล้วโดยไม่พึ่งพานาฬิกาเครื่องลูก) ใน `debounced-issue-push.ts` และ `PortalProvider.tsx`; ขยาย `mergeQueuedIssueMetadata` ให้รวมฟิลด์ที่แก้ค้างไว้ครบทั้ง 18 ฟิลด์; และปรับคำสั่งแนบรูป/เปลี่ยนบทบาทภาพ/ลบรูป/คอมเมนต์ใน `BuildingWorkspaceProvider.tsx` ให้ดึงสถานะล่าสุดจาก `getIssueForEdit`
- **แยกสิทธิ์ประเด็นแบบร่าง (`Draft`), แก้ Stale Closure & จัดการผู้ปิดงาน (`web-portal`)**: เพิ่ม `canViewIssueOnWeb` ใน `issue-permissions.ts` เพื่อซ่อนประเด็น `isPublished = false` จากสมาชิกที่ไม่ใช่ผู้สร้างและไม่ใช่ Admin ทั้งใน `/api/issues`, `PortalProvider.tsx`, `Building3dWorkspace.tsx`, รายงาน (`report-filter.ts` / `ClearanceReportPanel.tsx`), และกระดิ่งแจ้งเตือน (`team-notifications.ts`); แก้ stale closure ใน `dispatchViewportCommand`; และซิงก์การบันทึก/ล้าง `closedBy` และ `closedAtUtc` ครบทั้ง quick status bar และ concurrent merge
- **ป้องกันเมมโมรีรั่วใน 3D, กู้คืน WebGL Context Loss & ดัชนี IFC แบบ O(1) (`TrackAViewport.tsx`)**: แยกวัสดุกลางออกจาก `disposeObjectResources` เพื่อไม่ให้วัสดุกลางพังขณะลบโมเดลระหว่าง Dim/Highlight แต่ยังคงทำลาย `origMaterial`, เรขาคณิต, เส้นวัดระยะ, และกริต 3D ครบทุกชิ้น; รองรับ `webglcontextlost`/`webglcontextrestored` พร้อมปุ่มโหลดฉาก 3D ใหม่แบบ 2 ภาษา (EN/TH); เปลี่ยน `extractedIndex.some` เป็น `Map` แบบ $O(1)$; และรีเซ็ต `sceneAnchorRef` เมื่อลบโมเดลออกทั้งหมด

### **v3.11.0.3** (2026-12-08) — Wave 2 Sync Integrity, Security & Anti-Freeze

**English**

- **R2 Upload Receipt, Immutable Archive Promotion & ZIP Bomb Bounds (`web-portal`)**: Defaulted `/api/cloud-sync/presign` to staging keys, required HMAC `uploadReceipt` and bounded stream checks (64 MB compressed / bounded entry decompression ignoring spoofed `@_size`) across `/api/cloud-sync/push`, `/api/cloud-sync/web-push`, `cloud-sync-push-guard.ts`, and `bimsync-parser.ts`, promoted all R2 pushes to immutable `archive-*` keys while discarding temp upload keys, and switched `pushCloudSyncPackage` to insert-only (`409` on cross-scope `packageId` reuse).
- **Timeline Merge Integrity, Fail-Closed Auth/RBAC & `DueDate`/`IssueType` Parity (`web-portal`)**: Normalized timeline entry IDs case-insensitively across `cloud-sync-rbac.ts` and `issue-snapshot-merge.ts`, blocked payload tampering on existing timeline IDs while keeping committed history immutable, made `getSnapshotStateForRbac` fail closed (`503`) when unprojected `cloud_sync_packages` exist, made `verifyDesktopToken` / `pollDesktopAuthSession` fail closed on Auth Admin lookup failure, and restored R1 presence (`optionalRawText` / `CARRIED_DESKTOP_METADATA`) for `DueDate` and `IssueType` across parser, merge, and `CreateIssueModal`.
- **Desktop Token DPAPI Encryption, HTTPS Guard, Mutation Sequences, Quarantine Rewind & Anti-Freeze (`Infrastructure/` & `Revit/`)**: Encrypted `CloudSyncBinding.Token` in `settings.xml` using Windows DPAPI (`dpapi:` prefix with seamless plaintext migration), enforced HTTPS (loopback HTTP only) in `CloudSyncClient` and `DesktopAuthClient`, replaced binary dirty flags with monotonic mutation sequences in `CloudSyncCoordinator` and `OneDriveAutoSyncCoordinator`, allowed quarantine pull-watermark rewind in `AppSettingsService.MergeCloudBindings` when no external writer changed disk, and added `_disposeCts` immediate HTTP cancellation in `CloudSyncCoordinator.Dispose()` plus cross-document guards in `RevitIssueManagerControl.TriggerSyncNow`.

**ภาษาไทย**

- **คุมความปลอดภัยอัปโหลด R2 & ป้องกัน ZIP Bomb (`web-portal`)**: ตั้งค่าเริ่มต้น `/api/cloud-sync/presign` เป็น staged key, บังคับตรวจ `uploadReceipt` + จำกัดขนาดไฟล์ 64 MB และจำกัดขนาดแตกไฟล์จริงทีละสตรีม (ไม่เชื่อค่า `@_size` ที่ปลอมมา) ใน `bimsync-parser.ts` / `cloud-sync-push-guard.ts`, ย้ายทุก R2 push ไปเก็บในคีย์ `archive-*` ที่แก้ทับไม่ได้แล้วลบทิ้งคีย์ชั่วคราว และเปลี่ยน `pushCloudSyncPackage` เป็น insert เท่านั้น (คืน `409` เมื่อชน `packageId` ต่าง Scope)
- **ความถูกต้องของ Timeline Merge, Fail-Closed Auth/RBAC & R1 Presence (`web-portal`)**: ปรับเทียบ Timeline ID แบบไม่สนตัวพิมพ์ใหญ่/เล็กทั้งใน `cloud-sync-rbac.ts` และ `issue-snapshot-merge.ts` พร้อมป้องกันการปลอมแปลงรายการประวัติเดิม, ให้ `getSnapshotStateForRbac` คืน `503` ทันทีเมื่อมีแพ็กเกจค้าง Projection และให้ `verifyDesktopToken` / `pollDesktopAuthSession` Fail Closed เมื่อติดต่อ Auth Admin ไม่ได้, พร้อมคืนระบบ R1 Presence (`optionalRawText` / `CARRIED_DESKTOP_METADATA`) สำหรับ `DueDate` และ `IssueType`
- **เข้ารหัส Token ด้วย DPAPI, บังคับ HTTPS, นับลำดับการแก้ & แก้ค้างตอนปิดโปรแกรม (`Infrastructure/` & `Revit/`)**: เข้ารหัส `CloudSyncBinding.Token` ใน `settings.xml` ด้วย Windows DPAPI (`dpapi:`), บังคับ HTTPS (ยกเว้น localhost) ใน `CloudSyncClient` และ `DesktopAuthClient`, ใช้ `_localMutationSeq`/`_pushedMutationSeq` กันเสียข้อมูลที่แก้ระหว่างกำลัง Push, อนุญาตให้ `MergeCloudBindings` ย้อน Watermark ตอน Quarantine Retry ได้, และเพิ่ม `_disposeCts` ยกเลิก HTTP ทันทีใน `CloudSyncCoordinator.Dispose()` รวมถึงตัวกันข้ามเอกสารใน `RevitIssueManagerControl.TriggerSyncNow`

### **v3.11.0.2** (2026-12-07) — Security & RLS Hardening, R7 RBAC Fix, Revit Runtime Guard & Web Portal Edit/Preset Parity

**English**

- **Supabase RLS & Global Suspension Hardening (Migration `016`)**: Locked down `cloud_sync_tokens`, `cloud_sync_packages`, `cloud_sync_logs`, `cloud_building_models`, and 12 legacy Migration `001` tables (`service_role` only + revoked direct `authenticated` DML defaults), removed cross-tenant `issues_assignee_or_member_update`, restored `fn_is_super_admin()` inside `fn_user_has_project_access()`, blocked globally suspended JWTs in RLS, revoked `desktop_user_tokens` upon global suspension, and restricted `projects` `DELETE` to Super Admins.
- **R7 Identity & Display Name Spoofing Fix (`web-portal`)**: Separated bracketed discipline watcher tokens (`[AR]`, `[MEP]`) from exact `,`/`;`-delimited Assignee tokens (eliminating substring & 2-letter code false positives), prevented conflicting/1-character display names in `/api/auth/profile` and `cloud-sync-push-guard.ts`, and scoped non-SuperAdmin `TeamAdmin` profile edits strictly to project metadata.
- **Desktop Sign-In URL Validation & Revit Runtime Guard**: Enforced HTTPS (loopback HTTP only) and same-origin `verificationUrl` validation in `DesktopSignInForm` + `DesktopAuthSession`; replaced hardcoded machine paths in `Revit/BIMIssueManager.Revit.csproj` with dynamic SDK/NuGet discovery and added host `.NET 8` vs `.NET 10` runtime compatibility checks in `BIMIssueManagerSetup.cs`.
- **Web Portal Edit Issue Modal, 3D Pushpin Settings, Free Orbit & Presets**: Added full `EditIssueModal` with base-snapshot concurrent diff patching, canonical timeline merge keys, required custom fields validation, live 3D Pushpin Settings parity, Navisworks-style Free Orbit, and desktop-matching `PresetComboBox` controls for `Type` and `Subtype` across Create/Edit/Batch modals.

**ภาษาไทย**

- **ปิดช่องโหว่ Supabase RLS & Global Suspend (Migration `016`)**: ล็อกตาราง Cloud Sync และ 12 ตารางจาก Migration `001` ให้เข้าถึงเฉพาะ `service_role` พร้อมลบ policy อ่าน/แก้ข้ามโครงการ, คืนสิทธิ์ `fn_is_super_admin()` ใน `fn_user_has_project_access()`, บล็อก JWT ที่ถูก Global Suspend ในระดับ RLS พร้อมเพิกถอน `desktop_user_tokens` และจำกัดสิทธิ์ลบ `projects` เฉพาะ Super Admin
- **รัดกุม R7 RBAC & ป้องกันสวมรอย Display Name บน Web Portal**: แยกแท็กสายงาน (`[AR]`, `[MEP]`) ออกจากสิทธิ์ `Assignee` พร้อมเทียบแบบ exact token แทนการค้นคำย่อย, บล็อกชื่อซ้ำ/ชื่อ 1 ตัวอักษรใน `/api/auth/profile` และ `cloud-sync-push-guard.ts`, และจำกัดการแก้ไขข้อมูลสมาชิกโดย `TeamAdmin` ไว้เฉพาะภายในโปรเจกต์
- **ตรวจสอบ URL เข้าสู่ระบบ & ตัวกันพลาด Runtime ของ Revit**: บังคับตรวจสอบ `https://` (ยกเว้น loopback) และ Origin ของ `verificationUrl` ใน `DesktopSignInForm` ก่อนเปิดเบราว์เซอร์; เปลี่ยน path ใน `BIMIssueManager.Revit.csproj` เป็นการค้นหา SDK/NuGet อัตโนมัติ และเพิ่มตัวตรวจ `.NET 8` vs `.NET 10` ของเครื่องผู้ใช้ใน Installer
- **Web Edit Issue Modal, ตั้งค่าหมุด 3D, Free Orbit & PresetComboBox**: เพิ่มหน้าต่างแก้ไขประเด็นเต็มรูปแบบพร้อม patch เฉพาะฟิลด์ที่แก้จริง, ตั้งค่าหมุด 3D, Free Orbit และช่องเลือก+พิมพ์เอง (`PresetComboBox`) สำหรับ `Type` และ `Subtype` ตรงกับ Navisworks ครบทุกหน้าต่าง

### **v3.11.0.1** (2026-12-06) — Non-Blocking Async Cloud Sync, Revit Modal Owner Fix & Web 3D/UX Polish

**English**

- **Non-Blocking Async & Cancellable Cloud Sync (Revit & Navisworks)**: Updated `CloudSyncClient`, `CloudSyncCoordinator`, `RevitCloudSyncDialog`, `SyncHubForm`, and `RevitIssueManagerControl.TriggerSyncNow` to run HTTP Ping and full Pull/Export/Push sync off the UI thread via `Task.Run` with live connecting/syncing status updates and `CancellationToken` support so `Cancel` / `X` stops pending transfers cleanly without freezing the window or marking status Offline/Error.
- **Revit DockablePane Modal Owner & Cloud Picker Strings Fix**: Added `ResolveDialogOwner()` fallback to Revit's `Process.MainWindowHandle` for modal dialogs opened from the WPF `DockablePane` (fixing `FindForm() == null`), and fixed 13 literal `&&` strings across `StringsEn.cs` / `StringsTh.cs` where `UseMnemonic = false` is set.
- **Web Portal 3D Highlight/Isolate & Compact UX Polish**: Fixed 3D Highlight/Isolate (Dim/Hide) matching for renamed Revit models & async IndexedDB/R2 model mounts, added Whole Building (`±0.5m`) Section Box mode, compact shared-affix Model Pills, collapsed SectionBox HUD by default, segmented Pin | Clash toolbar, compact Issue Detail header/description, unified Member & Project Directory drawer, and mobile Issue List scrolling.

**ภาษาไทย**

- **แก้หน้า Sync Cloud ค้าง (Async + กดยกเลิกได้ทั้ง Revit & Navisworks)**: อัปเดต `CloudSyncClient`, `CloudSyncCoordinator`, `RevitCloudSyncDialog`, `SyncHubForm` และ `RevitIssueManagerControl.TriggerSyncNow` ให้ย้าย `Ping` และ `SyncNow` ไปทำงานบน Thread เบื้องหลัง (`Task.Run`) พร้อมสถานะสด, กันกดซ้ำ และรองรับ `CancellationToken` ให้กดปุ่ม `Cancel` หรือ `X` ยกเลิกได้ทันทีโดยไม่ค้างหน้าจอและไม่ติดสถานะ Offline/Error
- **แก้ Modal Owner ใน Revit DockablePane & ข้อความ `&&` เกิน**: เพิ่ม `ResolveDialogOwner()` ผูกหน้าต่าง Modal กับ `MainWindowHandle` ของ Revit เมื่อเปิดจาก WPF `DockablePane` และแก้ข้อความ `&&` ที่แสดงเกิน 13 จุดใน `StringsEn.cs` / `StringsTh.cs`
- **แก้ Web Portal 3D Highlight/Isolate & ปรับ UX กะทัดรัด**: แก้ปัญหา Dim/Hide สีแดง-เขียวไม่ตรงโมเดล Revit เมื่อเปลี่ยนชื่อหรือโหลดจาก IndexedDB/R2 แบบ async, เพิ่ม Section Box ครอบทั้งอาคาร, ย่อป้ายชื่อโมเดล, ซ่อน SectionBox HUD เริ่มต้น, รวมปุ่ม Pin | Clash, กระชับหัว/คำอธิบาย Issue, รวมหน้าต่างแก้ไขสมาชิกและทำเนียบทีมเป็น Drawer เดียว และแก้การเลื่อนรายการ Issue บนมือถือ

### **v3.11.0.0** (2026-12-06) — Unified Cloud Team Directory, Cloud-First UI, Web 3D Navisworks Orbit/Zoom & Clash/Viewpoint Parity

**English**

- **Navisworks-Style Web 3D Orbit & Smooth Scroll Zoom**: Upgraded Web 3D navigation with True Off-Axis Pivot Constrained Orbit (`navis-orbit-math.ts` — zero camera jump, cursor-first pivot), Select/Orbit/Pan toolbar toggle, sub-millisecond AABB depth-aware scroll zoom (`~24%`/notch), and 60fps smooth zoom glide while keeping Orbit and Pan crisp 1:1.
- **Web Clash-to-Issue & Viewpoint Parity**: Synced Clash Auto-Assign Rules to Web Clash Creation, added Batch Clash Create Pre-fill Modal (`BatchClashCreateModal`) and HTML5 Canvas Before-Snapshot Image Markup Editor (`ImageMarkupEditor`), applied `CameraPose.SectionBox` fallback clipping in Navisworks (`IssueViewpointNavigation`), and added 1-click **Create Saved Viewpoints for Web/Revit Issues...** under Navisworks Tools.
- **Unified Cloud Team Directory (Migration `015`) & Cloud-First UI**: Unified Supabase `project_members` (`directory_role`, `department`, `discipline_code`) + `projects` (`role_presets_json`, `clash_auto_assign_rules_json`) as Single Source of Truth via `/api/cloud-sync/team-directory`, eliminated duplicate `@Mention` entries, auto-synced Desktop local offline cache while preserving Windows Account machine bindings, and hid Legacy OneDrive Channel behind Settings (`ShowLegacyOneDriveSync`) while retaining Manual `.bimsync`.

**ภาษาไทย**

- **Web 3D Orbit แบบ Navisworks & Scroll Zoom ลื่นไหล**: อัปเกรดการหมุน 3D ด้วย True Off-Axis Pivot Constrained Orbit (`navis-orbit-math.ts` — ไม่กระชากและยึดจุดใต้เคอร์เซอร์ก่อนเสมอ), ปุ่มสลับ Select/Orbit/Pan บนแถบเครื่องมือ, เปลี่ยน Raycast ลึกใต้เมาส์เป็น AABB ระดับต่ำกว่า 1ms พร้อมระยะซูม ~24%/notch และ 60fps Smooth Zoom Glide โดยยังคงหมุน Orbit/Pan คม 1:1 ไร้แรงเฉื่อย
- **Web Clash-to-Issue & Viewpoint Parity ครบชุด**: ซิงก์ Clash Auto-Assign Rules เข้าหน้าสร้าง Issue จาก Clash บนเว็บ, เพิ่ม Batch Clash Create Pre-fill Modal และเครื่องมือวาด Image Markup บนภาพ Before ด้วย Canvas; ฝั่ง Navisworks รองรับ `CameraPose.SectionBox` fallback และคำสั่งสร้าง Saved Viewpoints สำหรับประเด็นจาก Web/Revit ในคลิกเดียว
- **Unified Cloud Team Directory (Migration `015`) & Cloud-First UI**: รวมรายชื่อทีม ตำแหน่ง แผนก สายงาน Role Presets และ Clash Auto-Assign Rules ไว้ที่ Supabase เป็นจุดเดียวผ่าน `/api/cloud-sync/team-directory` แก้ปัญหาชื่อซ้ำใน `@Mention` และซิงก์ลงแคชออฟไลน์บน Desktop โดยไม่ซ้ำซ้อนข้ามเครื่อง; พร้อมซ่อน Legacy OneDrive Channel ไว้ใน Settings (`ShowLegacyOneDriveSync`) ให้ Cloud Sync เป็นทางหลักโดยคง Manual `.bimsync` ครบถ้วน

### **v3.10.0.0** (2026-12-06) — Cross-System Reliability, Server RBAC, 3D Precision, R2 Compaction & Realtime Handshake

**English**

- **Cloud Sync Integrity & Field-Level Merge (`R1`, `R2`, `R3`, `R11`, `R12`)**: Unified deterministic building `ChannelId` (`sameChannelPeer = true`) for Cloud packages, lossless Desktop ↔ Web round-trip for `StartDate` / `IssueSubtype` / `CreatedAtUtc` / `CustomFieldValues` / `ViewpointReference`, canonical server `DisplayId` allocation, field-level merge with server clock guard + conflict alerts, and Navisworks `CameraPose` / `PinMeters` Viewpoint fallback for Web and Revit issues.
- **Governance, Safety Guards & Workflow Parity (`R4`, `R7`, `R15`, `R16`)**: Added Dual Auto-Sync mutual-exclusion guard (Cloud vs OneDrive), server-side per-issue RBAC + real-time `is_suspended` enforcement with Supabase `project_members` as Team Directory single source of truth (plus migration `009` `service_role` trigger fix), Web Draft/Publish & Delete Tombstone parity, and automatic Cloud/OneDrive watermark reset + sync pause during Backup Restore.
- **3D Precision, Storage Compaction, Realtime & Handshake (`R5`, `R6`, `R8`, `R9`, `R10`, `R13`, `R14`)**: Upgraded Web 3D camera restore (`fov`, `up`, `isPerspective`, rotated `sectionBox`), typed `ifcExpress` vs `revit` element references + `clashModelMatches`, per-model `OriginOffset` (Migration `013`) + Desktop `CoordinateMode` mismatch guard, R2 content-addressed media + safe compaction + staging lifecycle, Desktop Poison Package Quarantine (3-strike permanent-error isolation + retry), Relational Cloud Issue tables + Supabase Realtime + Signed Media auto-retry (Migration `014`), and Client Version/Schema Handshake (`X-BIM-Client-Version` / `X-BIM-Schema-Version` with update banners).

**ภาษาไทย**

- **ความสมบูรณ์ของการซิงก์ & Field-Level Merge (`R1`, `R2`, `R3`, `R11`, `R12`)**: รวม `ChannelId` ของแพ็กเกจ Cloud Sync ต่ออาคารให้ตรงกัน (`sameChannelPeer = true`), รักษาข้อมูล `StartDate` / `IssueSubtype` / `CreatedAtUtc` / `CustomFieldValues` / `ViewpointReference` ครบทั้ง Web ↔ Desktop, จัดสรร `DisplayId` กลางบนเซิร์ฟเวอร์ป้องกันเลข Issue ชนกัน, เปลี่ยนการ Merge เป็นรายฟิลด์พร้อมตัวกัน Clock Skew + แจ้งเตือน Conflict และรองรับ Navisworks Go to Viewpoint จาก `CameraPose` / `PinMeters` สำหรับประเด็นจาก Web และ Revit
- **การคุมสิทธิ์, ระบบป้องกันซิงก์ซ้ำ & Draft/Delete Parity (`R4`, `R7`, `R15`, `R16`)**: ป้องกันเปิด Dual Auto-Sync (Cloud + OneDrive) พร้อมกัน, เพิ่ม Server-side Per-Issue RBAC + ตรวจ `is_suspended` แบบเรียลไทม์โดยยึด `project_members` บน Supabase เป็นแหล่งข้อมูลทีมหลักเดียว (รวมตัวแก้ Trigger migration `009` สำหรับ `service_role`), เพิ่มปุ่ม Draft/Publish และ Delete (Tombstone) บน Web ซิงก์ลบข้ามแพลตฟอร์ม, และรีเซ็ต Cloud/OneDrive Watermark + หยุด Auto-Sync อัตโนมัติขณะ Restore Backup
- **ความแม่นยำ 3D, R2 Compaction, Realtime & Handshake (`R5`, `R6`, `R8`, `R9`, `R10`, `R13`, `R14`)**: อัปเกรด Web 3D Restore Camera (`fov`, `up`, `isPerspective`, rotated `sectionBox`), แยกแท็ก Element Ref (`ifcExpress` vs `revit`) + จับคู่ชื่อโมเดลด้วย `clashModelMatches`, รองรับ `OriginOffset` รายโมเดล (Migration `013`) + เตือน `CoordinateMode` ไม่ตรงบน Desktop, จัดเก็บสื่อบน R2 ตาม SHA-256 + Compaction + Staging Lifecycle, ระบบ Quarantine แพ็กเกจเสียถาวรครบ 3 ครั้ง + ปุ่มลองใหม่บน Desktop, ตาราง Relational Cloud Issues + Supabase Realtime + โหลดรูปซ้ำเมื่อ Signed URL หมดอายุ (Migration `014`), และระบบตรวจเวอร์ชัน Client/Schema Handshake พร้อมแถบแจ้งเตือนอัปเดต

### **v3.9.0.0** (2026-12-04) — Direct 3-Way Cloud Sync & Account-Bound Cloud Project Picker

**English**

- **Direct 3-Way Cloud Sync**: Sync Revit ↔ Web Portal ↔ Navisworks directly through Cloudflare R2 + Supabase, with `includeSelf` hydration to retrieve packages uploaded by the same account or device when initializing a local database.
- **Cloud project and building selection**: Use the shared `CloudProjectPickerControl` in Revit (`RevitCloudSyncDialog`) and Navisworks (`SyncHubForm`, with separate Cloud Sync / OneDrive tabs). Connect directly with the signed-in account (Account-Bound) without pasting a Pairing Code; support Viewer (Pull-Only), a building-switch warning with Watermark reset, and `bimcloud://` codes as a secondary connection mode.
- **Web Portal API & tooltips**: Add `/api/cloud-sync/catalog` to list accessible projects and buildings, share project-level permission checks across ping/pull/presign/push, and provide bilingual EN/TH Rich Hover Tooltips for the Cloud connection controls.

**ภาษาไทย**

- **Direct 3-Way Cloud Sync**: ซิงก์ตรง Revit ↔ Web Portal ↔ Navisworks ผ่าน Cloudflare R2 + Supabase พร้อม `includeSelf` hydration เพื่อดึงแพ็กเกจที่บัญชีหรืออุปกรณ์เดียวกันเคยอัปโหลดมาเติมฐานข้อมูลในเครื่องเมื่อเริ่มใช้งาน
- **เลือกโครงการและอาคารจาก Cloud โดยตรง**: ใช้ `CloudProjectPickerControl` ร่วมกันใน Revit (`RevitCloudSyncDialog`) และ Navisworks (`SyncHubForm` แยกแท็บ Cloud Sync / OneDrive) เชื่อมด้วยบัญชีที่เข้าสู่ระบบ (Account-Bound) โดยไม่ต้องวาง Pairing Code; รองรับ Viewer (Pull-Only), แจ้งเตือนเมื่อสลับอาคารพร้อมรีเซ็ต Watermark และยังวางรหัส `bimcloud://` เป็นโหมดรองได้
- **Web Portal API & Tooltips**: เพิ่ม `/api/cloud-sync/catalog` สำหรับแสดงโครงการและอาคารที่มีสิทธิ์เข้าถึง ใช้การตรวจสิทธิ์ระดับโครงการร่วมกันทั้ง ping/pull/presign/push และเพิ่ม Rich Hover Tooltips สองภาษา EN/TH ให้ชุดควบคุมการเชื่อมต่อ Cloud

### **v3.8.0.0** (2026-12-03) — Unified Login Hub (Web + Navisworks + Revit) & Locked Owner Super Admins
- **Web Portal Unified Auth & Locked Super Admins**:
  - เพิ่ม Supabase Migration `006_unified_login_and_owner_lock.sql` (`is_locked_owner` + Trigger `trg_protect_locked_super_admins`, ตาราง `desktop_auth_sessions` และ `desktop_user_tokens`) ป้องกันการลบ/แก้/ปลดล็อก 3 อีเมลผู้สร้างระบบแม้ผ่าน `service_role`
  - รองรับ 3 ช่องทางบน [AuthSignInScreen.tsx](web-portal/src/components/AuthSignInScreen.tsx) (Email OTP, Google, Microsoft/M365), เพิ่มหน้าอนุมัติอุปกรณ์ `/auth/desktop`, Endpoint `/api/auth/admins` และ `/api/auth/desktop/{start,approve,poll,me,logout}` พร้อมตรวจ `X-BIM-Desktop-Token` ใน `/api/cloud-sync/push` และแก้ไข `hasRequiredProjectRole` (`writer` ไม่รวม `Watcher`)
- **Shared Desktop Auth (`Navisworks` & `Revit`) + Mode A Gate**:
  - เพิ่ม `BuiltinSuperAdminRegistry`, `DesktopAuthSession`, `DesktopAuthStore` (เข้ารหัส Windows DPAPI `CurrentUser` ที่ `%LocalAppData%\BIMIssueManager\auth-session.dat`), `DesktopAuthClient`, `DesktopAuthService` (Offline Grace 14 วัน) และ `DesktopSignInForm` แชร์ใช้ชุดเดียวกันทั้ง Navisworks และ Revit
  - เพิ่มปุ่มบัญชีบน Header ทั้ง [IssueManagerControl](Presentation/IssueManagerControl.cs) และ [RevitIssueManagerControl](Revit/Presentation/RevitIssueManagerControl.cs), แถบ Cloud Account ใน [SettingsForm](Presentation/SettingsForm.cs), Gate โหมด A ใน [SyncHubForm](Presentation/SyncHubForm.cs) (คงการทำงานออฟไลน์สำหรับ Local SQLite/OneDrive) และป้องกัน `AppSettings.UserEmail` ไม่ให้ยกระดับสิทธิ์ Admin โดยไม่มี Session ที่ยืนยันแล้ว

### **v3.7.1.1** (2026-12-03) — Cloud Sync Contiguous Watermark & Server-Side Auth/R2 Security Hardening
- **Navisworks Cloud Sync Reliability (`CloudPullWatermarkTracker`)**:
  - แก้ `CloudSyncCoordinator.ExecuteSyncInternal` ให้เรียงแพ็กเกจตามเวลาและเลื่อน `LastPullWatermarkUtc` เฉพาะเมื่อวิเคราะห์และ `ApplyMerge` สำเร็จเรียงตามลำดับ — หากมีแพ็กเกจที่ล้มเหลวชั่วคราว (เช่น ไฟล์ถูกล็อก/SQLite busy) จะหยุด Watermark ไว้ก่อนแพ็กเกจนั้น, ไม่เอา `ServerTimeUtc` มาทับ และแจ้งสถานะ `Error` เพื่อลองใหม่รอบถัดไปโดยไม่ข้ามข้อมูล
- **Web Portal Server Auth, R2 Key Binding & Fail-Closed Persistence**:
  - เพิ่ม `src/lib/server-auth.ts` ตรวจ Supabase JWT และสิทธิ์ `TeamAdmin` / `Assignee` / `Watcher` / `SuperAdmin` บน `/api/cloud-sync/{presign,web-push,pull,tokens}`, `/api/cloud-models` และ `/api/storage/signed-upload` พร้อมบันทึก `actor`/`uploadedBy` จาก session จริง
  - เพิ่ม `isValidBimsyncR2Key`, `isValidModelR2Key`, HMAC `signUploadReceipt` / `verifyUploadReceipt` และ `verifyR2ObjectExists` ป้องกันการปลอม `storageKey` ข้ามโครงการ และปรับ `cloud-sync-store` / `cloud-models-store` ให้ Fail Closed (`502`/`503`) เมื่อ Supabase เขียนไม่สำเร็จโดยไม่ไหลลง `local_dev` บน Production

### **v3.7.1.0** (2026-12-03) — Cloudflare R2 Presigned Cloud Sync (`.bimsync` & Daily `.ifc`) & Web Portal Option B UX
- **Navisworks ↔ Cloudflare R2 Direct Transfer (`CloudSyncClient` / `CloudSyncCoordinator`)**:
  - เพิ่มการขอ Presigned URL (`POST /api/cloud-sync/presign`) ก่อนอัปโหลด เพื่อยิงไฟล์ `.bimsync` ขนาดใหญ่ (เช่น TOWER 5 C `10.7+ MB`) ตรงเข้า Cloudflare R2 (`PUT`) แล้วส่งเฉพาะ Metadata (`storageProvider: "r2"`, `storageKey`, `byteSize`) เข้า `/api/cloud-sync/push` ลดภาระ Supabase PostgreSQL และผ่านเพดาน 4.5 MB ของ Vercel Serverless (ยังรองรับการซิงก์แบบ Inline Base64 ย้อนหลังอัตโนมัติ)
  - อัปเกรดขา Pull (`ResolvePackageBytes`) ให้ดาวน์โหลดไฟล์จาก Presigned `downloadUrl` ของ R2 และเก็บ Watermark อย่างปลอดภัยหากโหลดไม่สำเร็จ
- **Web Portal Daily `.ifc` Sync & Option B UX Upgrades**:
  - เพิ่ม `src/lib/r2-storage.ts` (Zero-dependency AWS SigV4 Presigner), Supabase Migration `005_r2_object_storage_sync.sql` (`cloud_building_models` + `GRANT` API Privileges) และ `/api/cloud-models` ให้ Coordinator อัปเดต `.ifc` รายวันขึ้น R2 และให้ทีมดาวน์โหลดเวอร์ชันล่าสุดลง IndexedDB อัตโนมัติ
  - ปรับ UI Web Portal ตาม Design System Option B: เมนูคลิกขวาบนการ์ด Issue (`IssueCardContextMenu`) พร้อม `?issue=` deep-link และ Lightbox ภาพ Before/After, แถบกรองสถานะแถวเดียว `CompactStatusFilter` (แก้จุดสี Tailwind purge), Dropdown `OutlinedSelect`, Stepper `WizardStepper` และแก้ไขการไฮไลต์ 3D Clash Side A (แดง) vs Side B (เขียว)

### **v3.7.0.0** (2026-12-03) — Direct Cloud Sync (Navisworks ↔ Web Portal / Supabase) & Web Modeler Workflow
- **Navisworks Direct Cloud Sync (`CloudSyncClient` / `CloudSyncCoordinator`)**:
  - เพิ่มการเชื่อมต่อตรงจาก Navisworks Desktop (`SyncHubForm`) ไปยัง Web Portal / Supabase ด้วย 1-Click Pairing Code (`bimcloud://v1?url=...&project=...&building=...&token=...`) โดยทำงานร่วมกับ OneDrive Sync ฝั่ง Revit ได้แบบคู่ขนาน
  - บันทึกการผูกบัญชีใน `<CloudSyncBindings>` ภายใน `settings.xml` (`AppSettingsService.MergeCloudBindings`) พร้อมส่งงาน `.bimsync` อัตโนมัติ (หน่วง 4 วินาที) และดึงอัปเดตจาก Web Modeler ทุก 15 วินาที พร้อม Rich Hover Tooltips (EN/TH) ครบทุกปุ่มและช่องกรอก
- **Web Portal Dual-Mode Cloud Sync & Modeler UX**:
  - เพิ่ม Supabase Migration `004_cloud_sync_tokens_and_realtime.sql`, Endpoint `/api/cloud-sync/{tokens,ping,push,pull,web-push}` (ทำงานได้ทั้งโหมด Supabase Cloud Live และ Local Relay `.cloud-sync-dev`), และหน้า `CloudSyncPanel` สำหรับสร้าง/เพิกถอน Pairing Code และดู Sync Feed สด
  - ยกระดับฝั่ง Modeler & Viewer: Quick-View Pills (`All / My Issues / Watching / InReview / Overdue`), ตัวกรอง `Assignee` & `Priority`, แถบเปลี่ยนครบ 5 สถานะ (รวม `Closed`) สำหรับ Assignee และ Admin, คลิก `#ElementID` เพื่อซูมโฟกัสในโมเดล 3D + คัดลอกเข้า Revit, วางรูป After ด้วย `Ctrl+V` และกระดิ่งแจ้งเตือนทีมสดบน Header

### **v3.6.1.0** (2026-11-28) — Option A+B Activity Timeline Redesign (Navisworks & Revit)
- **ปรับโฉม `Activity Timeline` ใน `TeamActivityForm.cs` ด้วย GDI+ (`ActivityTimelinePanel`)**:
  - ใช้ **เส้น Timeline แนวตั้ง + จุดสีแยกหมวดหมู่** (`Brand` น้ำเงิน, `Warn` เหลืองส้ม, `Info` ฟ้าอมเขียว, `Slate` เทา, `Success` เขียว) แทน `TextBox` + อีโมจิ `○`/`●` ที่เรนเดอร์แตก
  - **จัดกลุ่มตามวันที่** (Date Divider) ลดความซ้ำซ้อนของวันที่หน้าทุกบรรทัด พร้อมย้ายเวลา `HH:mm` ชิดขวาของแต่ละการ์ด
  - **สไตล์การ์ด Option A+B ครบทุกหมวด (`COMMENT`, `STATUS`, `MEDIA`, `UPDATE`, `CREATED`)**: ติดป้ายหมวดสี + แถบสีด้านซ้าย + ดันข้อความสำคัญขึ้นบรรทัดบน (ไฮไลต์ `@Mention` ในคอมเมนต์, แคปซูลเปลี่ยนสถานะ, แสดงค่าเปลี่ยน `Old → New` สำหรับการแก้ฟิลด์เดี่ยวผ่าน `TeamActivityItem.FieldChangePreviousValue` / `FieldChangeNewValue` จาก `GetRecentTeamActivity`) แล้ววางชื่อผู้กระทำ + Avatar + รหัส `[CODE]` ไว้บรรทัดรอง
  - เพิ่มแถบกรองในหน้า Preview (**`ทั้งหมด` / `ความคิดเห็น` / `สถานะ & ประวัติ` / `ยุบซ้ำ`**) พร้อม Rich Hover Tooltips (EN/TH) และยุบรายการบันทึก Viewpoint/รูปซ้ำติดกัน รวมถึง Setup ตอนสร้างประเด็น พร้อมปุ่ม **`ดูย่อย` / `ซ่อน`** คลิกกางดูรายครั้งได้ทันที
- รวมงานจาก `v3.6.0.1` (ปุ่ม `About` บน Navisworks Ribbon) และ `v3.6.0.2` (แก้ปุ่ม `+ Photo (After)` ฝั่ง Revit ไม่ให้ขอบบนขาด)

### **v3.6.0.2** (2026-11-28) — Revit Reply Button Vertical Clipping Fix
- **ปรับความสูงและ Padding ปุ่มแนบรูป/ส่งคำตอบ (`RevitIssueManagerControl.Layout.cs`)**:
  - เพิ่มความสูง `replyHost` จาก `52px` เป็น `66px` (`Padding(0, 6, 0, 0)`) และขยายความกว้าง `replyButtonsPanel` เป็น `156px`
  - ปรับ `_attachPhotoButton` (`+ Photo` / `+ Photo (After)`) และ `_sendReplyButton` (`Send Reply`) ให้สูงเท่ากันที่ `28px` พร้อม `Padding(8, 0, 8, 0)`, `TextAlign = ContentAlignment.MiddleCenter` และ `UseMnemonic = false` เพื่อไม่ให้ตัวอักษรด้านบนถูกตัดทั้งภาษาอังกฤษและภาษาไทย

### **v3.6.0.1** (2026-11-28) — Navisworks Ribbon About Button
- **ย้าย `About BIM Issue Manager` ไปไว้บนแถบ Ribbon (`BIMIssueManagerRibbon.xaml`, `BIMIssueManagerPlugin.cs`, `IssueManagerControl.cs`)**:
  - เพิ่มกลุ่ม `Info` (`ID_BIMIssueManager_About` — ปุ่ม `About`) ข้างกลุ่ม `Issues` บนแท็บ `BIM Issue Manager` ของ Autodesk Navisworks พร้อมไอคอน `About16.png` / `About32.png` (ทั้งไฟล์บนดิสก์และ Embedded Resource fallback)
  - ปรับคำสั่ง `BIMIssueManagerPlugin.ExecuteCommand` / `CanExecuteCommand` และ `ApplyIconToItems` ให้รองรับหลายปุ่มบน Ribbon โดยดึง `ActiveDatabase` จาก `BIMIssueManagerDockPanePlugin` เมื่อเปิด DockPane อยู่ (และเปิดดูคู่มือ/Changelog ได้แม้ยังไม่เปิด DockPane)
  - นำรายการ `เกี่ยวกับ BIM Issue Manager...` ออกจากเมนู `☰ Tools` เพื่อให้แถบเครื่องมือใน DockPane กระชับขึ้น

### **v3.6.0.0** (2026-11-28) — Explicit Before / After Image Role Tagging (Option B & Schema v21)
- **ฐานข้อมูล SQLite Schema v21 & Auto-Tagging (`IssueDatabase`, `IssueDatabaseMigrator`)**:
  - เพิ่มคอลัมน์ `ImageRole` (`'Before'` / `'After'` / `''`) ในตาราง `IssueImages` พร้อม Migration v20→v21 ที่ Backfill รูปเก่าสุดของแต่ละประเด็นเป็น `Before` และรูปใหม่สุดเป็น `After` อัตโนมัติ (อัปเดต `IssueBackupService.ValidateDatabase`)
  - เมื่อแนบหรือจับภาพใหม่ รูปแรกจะถูกติด Tag `Before` และรูปถัดไปจะถูกติด Tag `After` อัตโนมัติ (คงสิทธิ์ `Before` รูปแรกไว้) พร้อมฟังก์ชัน `SetIssueImageRole` ที่บันทึกประวัติ `ImageRole` และอัปเดต `UpdatedAtUtc`
- **Unified Before/After Resolution (`IssueImageRoleHelper`) & `.bimsync` Role Sync**:
  - ใช้ตัวคำนวณกลาง `IssueImageRoleHelper` เพื่อเลือกภาพ `Before` / `After` ให้ตรงกัน 100% ทั้งใน `BeforeAfterImageCompareForm`, `IssueReportDataBuilder` (Print/HTML Visual Report), และ `MeetingPackDataBuilder` (ทั้ง DB หลักและ DB อาคารรองแบบ Read-Only)
  - ซิงก์ `ImageRole` ผ่านแอตทริบิวต์ `role` ใน `.bimsync` (`sync-manifest.xml`) โดยคงความเข้ากันได้ย้อนหลังกับแพ็กเกจก่อน v21 (ไม่ล้าง Tag เดิมเมื่อไม่มีแอตทริบิวต์ `role`)
- **Navisworks & Revit Before / After Attach UX & Rich Hover Tooltips**:
  - **Navisworks (`IssueImagesForm`)**: เพิ่มป้าย `BEFORE` / `AFTER ✓` / `REF` บนการ์ดภาพ, ปุ่ม `Set Before` / `Set After` + เมนูคลิกขวา (`Set Before` / `Set After` / `Clear Role Tag`), ปุ่ม `+ Add File... / + Add After...`, Smart Dynamic Labels (`+ Capture After`) + แถบสถานะคู่ภาพ (`Images.StatusPairReady` / `Images.StatusBeforeOnly`) และรีโหลด Grid/OneDrive Sync ทันทีเมื่อแก้รูปหรือเปลี่ยน Role
  - **Revit (`RevitImageGalleryForm` & `RevitIssueManagerControl`)**: เพิ่มป้าย `[BEFORE]` / `[AFTER ✓]` ในรายการภาพ, ปุ่ม `Set Before` / `Set After`, สถานะคู่ภาพด้านบน, ปุ่ม `Snapshots (N) · ✓ B/A` และ Smart Dynamic Labels (`Capture 3D (After)` / `Attach After Photo` / `+ Photo (After)`) พร้อม `UiTheme` Rich Hover Tooltips (EN/TH) ครบทุกปุ่ม

### **v3.5.0.0** (2026-11-28) — BIM Meeting Pack Complete Overhaul (6 Upgrades)
- **#1 เลื่อนรอบประชุมในคลิกเดียว (`Advance to Next Meeting →` + `Undo Rollover`)**:
  - เก็บสถิติรอบปัจจุบันเป็น Baseline (`PreviousMeetingSnapshot`), ยก `Next Date / Next Time / Next Room` ขึ้นมาเป็นรอบปัจจุบัน, เพิ่มเลข `Meeting #` และ `Cycle` อัตโนมัติแบบคง Zero-Padding (เช่น `BIM-MTG-04` → `BIM-MTG-05`), และเลื่อน `Next Meeting Date` ไปอีก `+7 วัน` พร้อมปุ่ม `↩ Undo Rollover`
- **#2 Excel AutoFilter & Print-Ready Landscape Setup**:
  - เปิด AutoFilter อัตโนมัติบนหัวตาราง `Issue Log` (จัดเรียงต่อเนื่องไม่มี merge คั่นกลางเมื่อเปิด AutoFilter) และ `Clash Detection`
  - ตั้งค่า Print-Ready แนวนอน Fit-1-Page-Wide, ซ้ำหัวตารางทุกหน้า (`_xlnm.Print_Titles`), และใส่หัว/ท้ายกระดาษพร้อมเลขหน้า `Page X of Y`
- **#3 Issue Scope Filter, 6-Sheet Picker, Priority/Watchers & Before/After Photos**:
  - เลือกขอบเขต Issue: `All Published`, `Active / Unclosed Only`, `Updated Last 7 Days`, หรือ `Current Main Grid Filter`
  - หน้า Options โฉมใหม่แบบ 2×2 Cards พร้อม Checkbox เลือกชีตครบทั้ง **6 ชีต** (แก้ไขข้อความเดิมที่ค้างว่า 5 ชีต)
  - เพิ่มคอลัมน์ **`Priority`**, **`Watchers`** (ดึงตาราง `IssueWatchers` จาก DB อาคารรองแบบ Read-Only ด้วย), และคู่รูป **`Before / After`** ทั้งโหมด `Place in cell` และ `Floating`
- **#4 Week-over-Week Delta (`+ / -`) & Native Excel Chart (Sheet 6)**:
  - คำนวณผลต่างเทียบสัปดาห์ก่อน/รอบก่อน (`Closed Δ`, `Unclosed Δ`, `Overdue Δ`, `Clashes Remaining Δ`) ใน Tab 3 Preview Strip, `Executive Overview`, และตาราง Delta บน Sheet 2 (`Minutes of Meeting`)
  - ฝัง **Native Excel Combo Chart** (`xl/charts/chart1.xml`: Clustered Column สำหรับ `Opened` / `Closed` + Line สำหรับ `Net Backlog`) ลงใน Sheet 6 (`Weekly KPI Trend`) ใช้งานร่วมกับรูป `Place in cell` ได้โดยไม่ชนกัน
- **#5 `MeetingPackForm` UX Parity (`Team Directory Sync` + `Role Dropdown` + Rich Hover Tooltips)**:
  - เพิ่มปุ่ม `Sync from Team Directory` ใน Tab 3, เปลี่ยนคอลัมน์ `Role` เป็น Dropdown ตาม Role Presets ที่เติม `Department` แบบ Read-Only ให้อัตโนมัติ, และติด Rich `UiTheme` Hover Tooltips (EN/TH) ครบทุกปุ่มและตัวเลือก
- **#6 One-Click Bundle Export (`Action Digest` + `Split Excel by Role / Department`)**:
  - เพิ่มตัวเลือกคัดลอกข้อความ **Action Digest (LINE / Teams)** ลงคลิปบอร์ดอัตโนมัติ (พร้อมปุ่ม `Preview Digest...`) และส่งออกไฟล์ Excel ย่อยแยกตาม **Role / Department** (`_MEP.xlsx`, `_ST.xlsx`, `_AR.xlsx`, ...) แบบ Atomic เขียนไฟล์ปลอดภัย

### **v3.4.2.2** (2026-11-28) — Settings User Identity Alignment Polish
- **จัดสมดุลฟอร์ม `USER IDENTITY (ISSUE HISTORY & SYNC)` (`SettingsForm.cs` — ใช้ร่วมกันทั้ง Revit & Navisworks)**:
  - เพิ่มแถว filler เปล่าด้านล่างสุด (`Percent 100F`) พร้อมล็อกทั้ง 3 แถวข้อมูลให้สูงเท่ากัน `34px` (ป้องกันไม่ให้แถวล่าง `Role` / `Department / Team` ยืดผิดสัดส่วน) และลดความสูงการ์ดเป็น `152px` ให้พอดีกระชับ
  - ตั้งคอลัมน์ Label ซ้าย-ขวาเท่ากัน (`124px` + `Margin(0, 0, 8, 0)`) และคอลัมน์ช่องกรอก `50% / 50%` โดยมีระยะเว้นกลาง `18px`
  - จัดกึ่งกลางแนวตั้งด้วย `Anchor = Left | Right` ทุกช่อง, เปลี่ยน `Role` Dropdown เป็น `FlatStyle.Standard` ให้มีกรอบขอบชัดเจนตรงแนวกับช่อง TextBox ข้างบน และคุมสีพื้นหลังช่อง Read-Only (`Windows User`, `Code`, `Department / Team`) เป็น `UiTheme.SurfaceAlt` เหมือนกันทั้งหมด

### **v3.4.2.1** (2026-11-28) — Menu Hover Tooltip Rendering & UI Alignment Polish
- **แก้ไข Hover Tooltip เมนู Dropdown ให้ขึ้นแม่นยำทั้งซ้ายและขวาจอ (`UiTheme.cs`)**:
  - เปลี่ยน `MenuRichToolTipController` จาก WinForms `ToolTip.Show` (ซึ่งติดปัญหาพิกัด `x` ติดลบและ Z-order หลัง `ContextMenuStrip`) มาเป็น `RichMenuToolTipPopup` แบบ Non-Activating (`WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TRANSPARENT`) ใช้ `DrawRichToolTipCard` วาดการ์ด `UiTheme` โดยตรง จึงเด้งขึ้นทันทีทั้งในเมนู `Tools` (ชิดขวาจอ), `Import ▾`, `Export ▾` (Navisworks) และเมนู Overflow (Revit)
- **ปรับขนาดปุ่ม `+ Add Preset` / `+ Add Member` (`TeamDirectoryManagerForm.cs`)**:
  - ปรับความสูงและระยะ `Margin` บน-ล่างของปุ่ม `+ Add Preset` และ `+ Add Member` ให้เท่ากับช่อง `ComboBox`/`TextBox` ข้างเคียงพอดี พร้อมเพิ่ม Rich Tooltip `Tip.TeamDir.AddPreset` (EN/TH)
- **แก้ไข Dashboard Donut Chart (`DashboardCharts.cs`)**:
  - คำนวณความสูงจริงของตัวเลขรวมและคำว่า `"issues"` แบบ DPI-safe จัดวางกลางวง Donut โดยไม่ตัดส่วนล่างของตัวเลขและไม่ให้ `"issues"` ซ้อนทับตัวเลข
- **จัดแนวกล่อง `Description`, `Comments` และปุ่ม `Post` (`IssueManagerControl.Layout.cs`)**:
  - ตัด `Margin` ส่วนเกินด้านซ้าย-ขวาของกล่อง `Description` / `Comments` และตั้งความสูงช่อง `Add a comment...` ให้เท่ากับปุ่ม `Post` ชิดขอบตรงแนวเดียวกัน

### **v3.4.2.0** (2026-11-28) — Hover Tooltips, Notification Popover Option 4 & Role/Identity Governance
- **Rich `UiTheme` Hover Tooltips ครบทุกเมนู (Navisworks & Revit)**:
  - เพิ่ม `UiTheme.AttachMenuRichToolTips` สำหรับแถบเมนู dropdown พร้อมคำอธิบาย 2 ภาษา (`Tip.Tools.*`, `Tip.Import.*`, `Tip.Export.*`, `Tip.Revit.*`, `Tip.TeamDir.*`) และแก้การแสดงผลเครื่องหมาย `&&` ในเมนู `Team Directory & Role Presets...`
- **Activity Notification Popover แบบที่ 4 & แก้บั๊กตัดเวลา (`1d a...`)**:
  - ย้ายปุ่ม **`Details ›`** ขึ้นมุมขวาบน, แสดง **Status Transition Pill** พร้อมสีสถานะ + เวลาที่แถวล่างซ้าย และจัด **`Go to Issue ↗`** ชิดล่างขวา (ใช้ร่วมกันทั้ง Navisworks และ Revit)
  - แก้การวัดความกว้างข้อความเวลา (`relWidth`) ให้ตรงกับฟอนต์ที่ใช้จริง (`MicroBoldFont` / `SmallFont`) เพื่อไม่ให้ `1d ago` ถูกตัดเป็น `1d a...`
- **คุมสิทธิ์ข้อมูลตัวตน (`Role` / `Department` / `Code` / `Windows Account`)**:
  - **Team Directory (`TeamDirectoryManagerForm`)**: ล็อกคอลัมน์ `Windows Account` เป็น Read-Only, ตัดช่องกรอก `Win User` ออก, เพิ่มปุ่ม **`Unlink PC`** เฉพาะ Team Admin (พร้อมป้องกันการปลดผูกเครื่องตัวเอง), ตัดแถว `Quick Preset` ที่ซ้ำซ้อน, และปรับ **`Role`** เป็น Dropdown (ทั้งในตารางและแถบ `+ Add Member`) โดยดึง `Department` และ `Code` มาเติมอัตโนมัติแบบ Read-Only (พร้อมซิงก์จาก Tab 2 มา Tab 1)
  - **Settings → Identity & Team (`SettingsForm`)** (ใช้ร่วมกันทั้ง Navisworks และ Revit): ปรับ `Role` เป็น `DropDownList`, ปรับ `Department / Team` และ `Code` เป็น Read-Only ที่ดึงค่าอัตโนมัติจาก Role พร้อม Live Hover Tooltips
- **ความสะอาดของเมนู Tools & Cross-System Stability**:
  - นำเมนู **`Renumber issues...`** ออกจากเมนู Tools เพื่อรักษาเลขอ้างอิง Issue ถาวรข้ามรายงานและ OneDrive Sync
  - รวบการแก้ไขจาก `v3.4.1.1`: Propagate `teamSyncFolder` ตรงแชนเนล, `CanonicalizeWatchers`, แท็บ/ตัวกรอง `@Mentions` ใน `TeamActivityForm` และ Watchers Picker ใน Revit `+ New Issue`

### **v3.1.0.0** (2026-11-22) — Real-Name Actor Tracking (`CreatedBy` / `ClosedBy`) & Cross-Peer History Sync (Schema v20)
- **ตั้งค่าชื่อจริงผู้ใช้งาน (User Display Name ใน Settings)**:
  - เพิ่ม `UserDisplayName` ใน `AppSettings` และช่องกรอก **`ชื่อที่แสดง (Display name)`** ใน `SettingsForm` (ทั้งฝั่ง Navisworks และ Revit) พร้อมแสดงชื่อที่จะบันทึกจริงและ fallback ไปใช้ Windows account (`Environment.UserName`) เมื่อเว้นว่าง
  - แก้ไข `SettingsForm` ให้รักษาค่าการเชื่อมต่อ OneDrive (`OneDriveSyncBindings`), Storage Mode และค่า Report เดิมไว้ครบทุกครั้งที่บันทึก
- **SQLite Schema v20 & Audit Attribution (`CreatedBy`, `UpdatedBy`, `ClosedBy`, `ClosedAtUtc`)**:
  - เพิ่มคอลัมน์ `CreatedBy`, `UpdatedBy`, `ClosedBy`, `ClosedAtUtc` ลงตาราง `Issues` พร้อม Migration v19 → v20 ที่ Backfill ข้อมูลเก่าจาก `IssueHistory` / `IssueHistoryChanges` ให้อัตโนมัติ และอัปเดต Backup validation ให้ครอบคลุม v1–v20
  - ล้างค่า `ClosedBy` / `ClosedAtUtc` อัตโนมัติเมื่อ Re-open Issue โดยยังคงชื่อผู้สร้าง (`CreatedBy`) ไว้อย่างถาวร
- **ซิงก์ชื่อจริงและ `IssueHistory` ข้ามไฟล์ `.bimsync`**:
  - ส่ง/รับ `<CreatedBy>`, `<UpdatedBy>`, `<ClosedBy>`, `<ClosedAtUtc>` และรายการ `<History>` ข้ามแพ็กเกจ `.bimsync` พร้อม Merging แบบกันซ้ำด้วย `Entry Id` และรักษาชื่อผู้สร้าง/ผู้ปิดจากเครื่องต้นทาง (ไม่ถูกเขียนทับด้วยชื่อเครื่องที่ Pull)
  - รองรับแพ็กเกจ v19 เก่าโดย fallback อัตโนมัติ
- **การแสดงผลและค้นหาทั้ง Navisworks และ Revit**:
  - **Navisworks Details & Search**: แสดงวันเวลาพร้อมชื่อผู้สร้าง (`CreatedAt · CreatedBy`) และเมื่อสถานะเป็น `Closed` จะเปลี่ยนช่องอัปเดตเป็น `Closed / ปิดเมื่อ` (`ClosedAt · ClosedBy`) พร้อมรองรับการค้นหาจากชื่อผู้สร้าง/ผู้ปิด
  - **Revit DockablePane (`RevitIssueManagerControl`)**: แสดง `สร้างโดย:` / `ปิดโดย:` / `อัปเดตโดย:` ในแถบ Metadata, เพิ่มปุ่ม **`ประวัติ...` (`History...`)** เปิด `IssueHistoryForm` ดูไทม์ไลน์ข้ามเครื่องได้โดยตรง, จับคู่ `My Issues` กับทั้ง Display Name / Windows Username และใช้ Display Name เมื่อตอบกลับ Comment

### **v3.0.0.0** (2026-11-21) — Revit 2025–2027 Add-in, 3D Pushpins, Capture 3D View, OneDrive Auto-Sync (`.bimsync`), Schema v19 & Unified Installer
- **Phase A: OneDrive Auto-Sync Channel (`.bimsync`)**:
  - เพิ่มช่องทางซิงก์ผ่านโฟลเดอร์ OneDrive / SharePoint ใน `SyncHubForm` + `OneDriveSyncChannelStore` / `OneDriveAutoSyncCoordinator` พร้อม Auto-Push (Debounce 4 วินาที), Auto-Pull (FileSystemWatcher + Poll 15 วินาที), Auto Re-number เลข `ISSUE-001` เมื่อเลขชน, Compact Channel และStatus Badge คลิกได้บน DockPane
- **Phase B: Camera Pose (Meters) + Revit Element Refs + SQLite Schema v19 + แถบ Revit Element IDs**:
  - **Domain & SQLite Schema v19**: เพิ่ม `IssueCameraPose` (ตำแหน่ง ทิศทาง กล้อง FOV/Scale และ `SectionBox` หน่วยเมตร), `IssueElementRef` (`Role`, `SourceModelFile`, `RevitUniqueId`, `RevitElementId`, `CategoryName`, `ElementName`), `PinMetersX/Y/Z` และ `CoordinateMode` (`Shared` เริ่มต้น) พร้อมตัวแปลง JSON แบบ Zero-dependency และ Migration v18 → v19 + Backup validation
  - **Navisworks Spatial & Revit Element Extractor (`NavisworksSpatialExtractor`)**: ดึงมุมกล้อง (แปลงเป็นเมตร), Section Box (~2.5 ม. รอบจุดชน/Pin) และ Revit Element ID / UniqueId / ชื่อไฟล์ต้นทาง `.nwc` จาก Clash Detective, Pin Picker, Batch Clash/Viewpoint Import, BCF Import และการบันทึก Viewpoint
  - **`.bimsync` Manifest Extensions**: ส่ง/รับ `<CoordinateMode>`, `<PinMeters*>`, `<Camera>`, `<ElementRefs>` ใน `sync-manifest.xml` พร้อม Merging ที่ไม่ลบข้อมูล 3D เดิมหากแพ็กเกจปลายทางไม่ได้แนบมา
  - **แถบ `Revit Elements` ตำแหน่งบนสุด (Row 0)**: ย้ายแถบแสดง Revit Element IDs ใน Navisworks Details ขึ้นมาอยู่ **Row 0** เพื่อให้มองเห็นและคัดลอก IDs ได้ทันทีโดยไม่ต้องเลื่อน Scrollbar
  - **แถบ `ชิ้นงาน Revit (Element IDs)` ใน Navisworks Details Panel**: แสดงสรุป Element IDs + ไอคอน 📷, Tooltip รายละเอียด UniqueId/Camera/SectionBox และคลิกเพื่อคัดลอก IDs สำหรับ `Select by ID` ใน Revit ได้ทันที
- **Phase C: Revit Add-in (`BIMIssueManager.Revit` — Revit 2025–2027 Resolve & Reply Only)**:
  - **Revit Add-in (`.NET 8 / .NET 10`, built `net10.0-windows` สำหรับ Revit 2026.5)**: สร้างโปรเจกต์ `Revit/BIMIssueManager.Revit.csproj` (รองรับปรับ `RevitTargetFramework` สำหรับ Revit 2025/2026/2027) แชร์ Domain, SQLite v19, Sync engine, และ UI Theme ร่วมกับ Navisworks พร้อม `RevitSqliteLoader` สำหรับโหลด `System.Data.SQLite` / `SQLite.Interop.dll` และ `RevitAsyncCommandQueue` (`IExternalEventHandler`)
  - **3D Zoom, Section Box & Host/Link Highlight (`RevitCoordinateBridge`, `RevitElementLocator`)**: แปลงพิกัด `Shared Coordinates` (`GetTotalTransform().Inverse` เมตร ↔ ฟุต) และ `Project Internal`, สร้าง/เปิดมุมมอง 3D `{BIM Issue View}`, ตัด Section Box รอบ Element หรือ Pin (~2.5 ม.), เลือกชิ้นงาน + Override สีไฮไลท์ทั้ง Host และ `RevitLinkInstance`
  - **Modeler DockablePane (`RevitIssueManagerControl`, `RevitOneDriveChannelDialog`, `RevitImageGalleryForm`)**: หน้าต่าง DockablePane สำหรับ **ดู ซูม ชี้เป้า แก้สถานะ ตอบกลับ และแนบรูป/ไฟล์เท่านั้น** (ไม่สร้าง/ลบ Issue ใน Revit), ค้นหาด้วย `#ElementId`, Quick Views (`All`, `My Issues`, `Open`, `In Review`), แถบ Responsive Priority+ (`More ▾`) และการเชื่อมโฟลเดอร์ OneDrive Sync ผ่าน Ribbon & Header Badge
  - **Revit Standalone Installer (`BIMIssueManagerRevitSetup.cs`, `Build-RevitInstaller.ps1`)**: สร้างตัวติดตั้ง `BIMIssueManager-Revit-Setup-3.0.0.0.exe` รองรับ Revit 2025–2027 (ติดตั้งทั้ง All Users `ProgramData` และ Current User `AppData` ไม่ต้องใช้สิทธิ์ Admin), อัปเกรดอัตโนมัติ และ Uninstall สะอาดครบถ้วน
- **Phase D: 3D Pushpins, Capture 3D View & Unified Installer**:
  - **Revit 3D Pushpins (`RevitPushpinContextServer`, `IDirectContext3DServer`)**: วาดหมุด 3D แยกสีตาม Status ลงบน 3D View โดยไม่สร้าง Geometry/Family ลงไฟล์ `.rvt`, ปุ่มเปิด/ปิดหมุด `3D Pins` และเครื่องมือ **`Pick Pin`** คลิกเลือกหมุดใน Viewport เพื่อสลับการ์ด Issue ทันที
  - **ถ่ายภาพ 3D View ตอบกลับในคลิกเดียว (`Capture 3D Snapshot`)**: สั่ง `doc.ExportImage` มุมมอง 3D ปัจจุบันแล้วแนบเป็น Snapshot + Push `.bimsync` กลับ OneDrive ทันที (ทั้งจาก Action Bar, Ribbon และหน้าต่าง `RevitImageGalleryForm`) พร้อมรองรับโมเดล Detached และขยายปุ่ม Toolbar/Banner ไม่ให้ถูกตัดขอบ
  - **Unified Installer (`BIMIssueManager-Setup-3.0.0.0.exe`)**: รวม Checkbox เลือกติดตั้งทั้ง **Navisworks Manage 2027** และ **Autodesk Revit (2025–2027)** ในไฟล์ติดตั้งตัวเดียว (และยังแยก `BIMIssueManager-Revit-Setup-3.0.0.0.exe` ไว้สำหรับทีม Modeler)

### **v2.4.5.3** (2026-11-20) — Meeting Pack Flush Columns & Attendees Ordering
- **ปรับคอลัมน์ตารางชิดขอบขวาเต็มพื้นที่ (`MeetingPackForm`)**:
  - เปิดใช้ `AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill` พร้อมสัดส่วน `FillWeight` + `MinimumWidth` และคงคอลัมน์แคบ (`Use`, `#`, `Minutes`) เป็นความกว้างตายตัว ทำให้ตารางทั้ง 3 แท็บ (`Buildings`, `Agenda`, `Attendees`) ขยายเต็มชิดขอบขวาโดยไม่มีช่องว่างขาวเหลือแม้ขยายหน้าต่าง
- **เพิ่มระบบจัดลำดับหน้า `3. Minutes & Attendees`**:
  - เพิ่ม `Order` ใน `MeetingAttendee` และคอลัมน์ **`ลำดับ (#)`** (อ่านอย่างเดียว) บน `_attendeesGrid` พร้อมปุ่ม **`+ เพิ่มรายชื่อ` (`+ Add Attendee`)**, **`↑`**, **`↓`** และเมนูคลิกขวาสำหรับ เพิ่ม / ย้ายขึ้น-ลง / ลบ โดยรันเลข `1, 2, 3...` ใหม่อัตโนมัติทุกการเปลี่ยนแปลง (ทั้งเพิ่มจากปุ่มและจาก `Roles Directory`)

### **v2.4.5.2** (2026-11-20) — Compact Responsive Image Viewer & In-Place Manage Mode Switch
- **เพิ่มปุ่ม `Manage Images` / `จัดการรูปภาพ` ในหน้าต่างดูรูป (`IssueImagesForm`)**:
  - เมื่อ **Double Click** รูปภาพจาก Card หรือ Table ใน DockPane แถบล่างจะมีปุ่ม **`Manage Images` (`จัดการรูปภาพ`) ชิดซ้ายสุด** และ **`Close` (`ปิด`) ชิดขวาสุด** พร้อมสลับเข้าโหมดจัดการรูปภาพได้ทันทีในหน้าต่างเดิม (`EnterManageMode`) และปิดการใช้งานอัตโนมัติในโหมด **Read-Only**
  - เมื่อปิดหน้าต่างหลังจากสลับเข้าโหมด Manage แล้ว DockPane จะเรียก `ReloadIssues()` เพื่ออัปเดต Thumbnail ให้ตรงล่าสุดทันที (`IssueManagerControl.OpenIssueImages`)
- **ออกแบบแถบปุ่มล่างแบบกระชับ + Responsive Priority+ Overflow**:
  - ลดความสูงแถบล่างเหลือ `42 px` เพื่อเพิ่มพื้นที่แสดงภาพ 3D ปรับชื่อปุ่มโหมดจัดการให้สั้นกระชับ (`+ Capture`/`+ จับภาพ`, `Markup`/`วาดแก้รูป`, `Paint`, `Remove`/`ลบ` พร้อม Tooltip เต็ม) ลด `MinimumSize` เหลือ `560 × 440` และรองรับเมนู **`More ▾` / `เพิ่มเติม ▾`** อัตโนมัติเมื่อย่อหน้าต่างแคบ

### **v2.4.5.1** (2026-11-20) — Clash Sync `Open` → `Active` Only Mapping
- **ปรับการเทียบเท่าของ `IssueStatus.Open` (`ClashIntegrationService.AreStatusesEquivalent`)**:
  - กำหนดให้ Issue สถานะ **`Open`** ตรงกับ Clash สถานะ **`Active` เท่านั้น** (แยกจาก `New`) เพื่อให้งาน Clash ที่ยังเป็น `New` ถูกเปลี่ยนเป็น **`Active`** ทันทีเมื่อสร้าง Issue, Batch Import, Auto-Push หรือกด **Push** ในหน้าต่าง Sync Clash
  - คงการทำงานขา **Pull** (`New` / `Active` → `Open`) และสถานะเตือน **`Clash ยังชนอยู่ (Re-opened)`** เมื่อ Issue `Closed` แต่ Clash กลับมาเป็น `New` หรือ `Active` ตามเดิม พร้อมอัปเดตข้อความคำอธิบาย Mapping ในหน้า Sync Clash และชุดทดสอบ `TestStatusMapping`

### **v2.4.5.0** (2026-11-19) — BIM Meeting Pack Overhaul (Excel Design, XML Buildings, Roles & Agenda Control)
- **รายงาน Excel ดีไซน์ Executive Corporate Navy (`MeetingPackExcelService`)**:
  - ปรับโทนสี หัวตาราง KPI Cards เส้นตาราง การตัดบรรทัด และการใส่รูปภาพในเซลล์ (`Place in cell` RichData และ `Floating in cell`) ให้สวยงามอ่านง่ายทั้ง 5 ชีต
- **เพิ่มอาคารจากไฟล์ Clash `.xml` โดยตรงและป้องกันการทับแถว Active (`MeetingPackForm` Tab 1)**:
  - รองรับการเลือก `.xml` ผ่าน **`+ เพิ่มอาคาร (.nwf / .db / .xml)...`** เพื่อสร้างแถวอาคารใหม่จากรายงาน Clash XML โดยตรงโดยไม่ต้องมี `.nwf` หรือ `.db` และแยกแถวอาคารใหม่อัตโนมัติ
  - เพิ่ม Guard ป้องกันและยืนยันก่อนทับแถวที่เปิดอยู่ (`Active`) ในปุ่ม **`+ นำเข้า Clash XML ให้แถวที่เลือก...`** และให้ปุ่ม **`รีเฟรช Snapshot Clash จากโมเดล Active`** เคลียร์สถานะ XML Override ได้
- **ระบบ Roles Directory และ Purpose Multiline (`MeetingPackForm` Tab 3)**:
  - เพิ่มปุ่มจัดการ **Roles Directory** (เพิ่ม/ลบบทบาทมาตรฐานพร้อม Persistence), ปุ่มเลือกหลายบทบาทพร้อมกันแบบ Responsive Multi-select Dropdown และกู้คืนการขึ้นบรรทัดใหม่ของช่อง `วัตถุประสงค์ (Purpose)` จาก Profile ที่บันทึกไว้
- **เพิ่ม ย้ายลำดับ และลบวาระการประชุมได้อย่างอิสระ (`MeetingPackForm` Tab 2)**:
  - เพิ่มปุ่ม **`+ เพิ่มวาระ`**, **`↑`**, **`↓`**, **`ลบรายการที่เลือก`** รวมถึงคีย์ **`Delete`** และเมนูคลิกขวา พร้อม **รันเลข `1, 2, 3...` ใหม่อัตโนมัติ** และแจ้งเตือนป้องกันไม่ให้ลบจนวาระว่างทั้งหมด
  - รองรับการแทรกสถิติ Clash / Issue Log / Action Items อัตโนมัติตามชนิดหัวข้อ (`LiveStatsKind`) แม้ลำดับแถวถูกย้ายหรือลบไปบางข้อ

### **v2.4.4.0** (2026-11-19) — Root Cause Filter & Saved View Persistence
- **เพิ่มเมนู Filter ตามสาเหตุหลัก (`สาเหตุหลัก ▾` / `Root cause ▾`)** บนแถบตัวกรอง:
  - เลือกกรองหลายค่าพร้อมกันได้ (`Multi-select`) ครบทั้ง **`ไม่ระบุ`**, **5 ค่ามาตรฐาน** (`Design Conflict`, `Clearance / Space`, `Modeling Oversight`, `Constructability`, `Missing Info`) และ **ค่า Custom ที่ผู้ใช้พิมพ์เพิ่มเอง**
  - รองรับการจับคู่ค่าแบบ Canonical (กรองได้ตรงกันทั้งข้อมูลที่เก็บเป็นภาษาไทยและภาษาอังกฤษ)
  - รองรับ Responsive Overflow อัตโนมัติ (ย้ายเข้าเมนู **`เพิ่มเติม ▾` / `More ▾`** พร้อมตัวนับและคำสั่งล้างตัวกรองรองเมื่อย่อ DockPane แคบ) และปุ่ม `รีเซ็ต`
- **บันทึกใน `SavedFilterViews`**: เพิ่มการจำค่าตัวกรองสาเหตุหลัก (`RootCausesCsv`) เมื่อสร้างและเรียกใช้มุมมองที่บันทึก โดยคง Schema v18 เดิมอย่างปลอดภัย

### **v2.4.1.0** (2026-11-19) — การเลือกแถวใน Clash Detective

แก้ปุ่ม ↗ ในการ์ดและตารางให้เลือก Clash Test เปิดกลุ่มแม่ และเลื่อนไปยังแถวที่ผูกกับ Issue ถ้าแถวนั้นถูกกรองออก ปุ่มจะแสดงข้อความให้ตรวจตัวกรองในหน้า Results

### **v2.4.0.0** (2026-11-18) — Operation Recovery, Deterministic Ownership (Schema v18) & Regression Safety Net
- **SQLite Schema v18 & Deterministic Ownership (`DatabaseOwner`, `IssueDatabaseMigrator`)**:
  - เพิ่มตาราง `DatabaseOwner`, `IdentityHistory`, `SyncPackages`, `BcfTopics` และ `OwnedViewpoints` พร้อมข้อมูลเจ้าของโมเดล/ฐานข้อมูล (`ModelId`, `DatabaseId`) และ Canonical Path (รองรับ Mapped Drive ⇄ UNC)
  - ป้องกันการเปิดฐานข้อมูลผิดโมเดล/ผิดตำแหน่งที่เก็บ, ป้องกัน storage ซ้อนกัน (รวมถึง junction/reparse points) และรองรับ **Save As / Move / Reconnect / Clone** ใน `SyncHubForm`
- **Operation & Crash Recovery (`MediaJournal`, `StorageRecovery`, `DocumentRecovery`, `ClashImportRecovery`, `SharedWriterLock`)**:
  - บันทึก Journal แบบจำกัดขอบเขตก่อนเขียน/แทนที่/ลบภาพ, ไฟล์แนบ, Backup, การย้าย Storage (`CopyDatabaseTo`), Saved Viewpoints และ Clash Import เพื่อให้กู้คืนหรือทำรายการต่อได้อย่างปลอดภัยเมื่อเกิด Crash หรือไฟล์ล็อก
  - แยกสิทธิ์ Reader/Writer ชัดเจนและเพิ่ม Writer Fence เพื่อป้องกันการเขียนทับจาก session เก่าที่หลุด Lock
- **Deterministic Import Identity, Backup Format 2 & Sync Manifest v2**:
  - ใช้ `ContentIdentity`, `SourceIdentity` และ `ImportIdentity` เพื่อรักษา GUID และป้องกันการนำเข้าซ้ำเมื่อ Retry สำหรับ Excel, BCF และ Clash (ทั้ง single และ group)
  - **Backup Format 2** ตรวจสอบ checksum/digest ของ SQLite และ attachments ใน staging ก่อนสลับไฟล์จริง พร้อม safety backup
  - **Sync Manifest v2** ตรวจสอบ SHA-256 ของแพ็กเกจ `.bimsync`, แยกการยืนยันเมื่อนำเข้าจากต่างโมเดล/ต่างเจ้าของ และป้องกัน tombstone ข้าม origin
- **ปุ่มลัด Viewpoint & Locate in Clash Detective (`Table View` & `Card View`)**:
  - เพิ่มปุ่มมุมขวาล่างในคอลัมน์ `Image` เมื่อประเด็นมี `ViewpointReference` (ทั้งกรณีมีภาพและไม่มีภาพ `No image`) โดยโหมด **Small / Medium** แสดงไอคอน `↗` (`22 × 18 px`) และโหมด **Large** แสดงป้าย `View ↗` / `ดู ↗` (สูง `17 px`)
  - **คลิกซ้าย** บนปุ่ม `↗` / `View ↗` เพื่อกระโดดไปยัง Viewpoint ทันที พร้อมเปิด/สลับ **Clash Detective** ไปชี้แถว Clash / Clash Group นั้นให้อัตโนมัติ (เฉพาะประเด็นที่มาจาก Clash) และ **คลิกขวา** บนปุ่ม (หรือเมนูคลิกขวาบนแถว/การ์ด) เพื่อเลือกใช้งานแยกเฉพาะ **ไปยังมุมมอง (`Go to viewpoint`)** หรือ **ค้นหาใน Clash Detective (`Locate in Clash Detective`)** ได้ตามต้องการ
- **รองรับการสร้าง Issue ใหม่จาก Clash / Viewpoint ที่เคยลบไปแล้ว**:
  - หากลบ Issue แล้วต้องการสร้างใหม่จาก Clash หรือ Saved Viewpoint เดิม ระบบจะแจ้งยืนยันก่อนเปิดฟอร์มและปลดล็อกเฉพาะ `SourceReference` บน Tombstone เดิม (ยังคง `IssueId` เดิมไว้เพื่อความปลอดภัยของ `.bimsync`) แทนการติด `Deleted issue identity cannot be reused`
- **ลดอาการกระพริบและ Render ซ้ำตอนสร้าง/โหลดรายการ Issue (`Card View` & `Table View`)**:
  - รวมการโหลดและเลือก Issue ใหม่หลังสร้างเป็นรอบเดียว, ป้องกันการล้าง `DataSource = null` และ `ShowSelectedIssue()` ซ้ำซ้อน พร้อมเพิ่ม Off-screen Bitmap buffer และป้องกัน `WM_ERASEBKGND` บน `IssueCardListBox`
- **Regression Test Suite (`BIMIssueManager.RegressionTests`)**:
  - เพิ่มชุดทดสอบอัตโนมัติครอบคลุม Schema migration v1→v18, Rollback, Recovery, Ownership, Reader/Writer lock, Excel/BCF/Sync และ Clash identity

### **v2.3.0.0** (2026-11-17) — 5-Status ACC Workflow & Multi-Building BIM Meeting Pack (`.xlsx`)
- **ระบบสถานะใหม่ 5 สถานะแบบ ACC (`Open`, `In Progress`, `Pending`, `In Review`, `Closed`) + Schema v17**:
  - เพิ่มสถานะ **`Pending` (`รอดำเนินการ`, สีเขียว)** และ **`In Review` (`รอตรวจสอบ`, สีเหลืองทอง)** พร้อมปรับหมุด 3D Pushpins, ป้ายบน Card/Table, Dashboard Summary และรายงานให้รองรับครบทั้ง 5 สถานะ
  - ตัด `IssueStatus.Resolved` ออกจาก BIM Issue Manager (ให้ `Resolved` เป็นระบบของ Navisworks Clash Detective เท่านั้น) พร้อม **Auto-Migrate Schema v16 → v17** ย้ายแถว `'Resolved'` เดิมเป็น `'Closed'` อัตโนมัติ และรองรับการแปลงค่า `'Resolved'` เก่าเมื่ออ่านฐานข้อมูลภายนอก / BCF / Excel
- **Navisworks Clash Sync Mapping ใหม่ (`ClashIntegrationService` & `ClashSyncForm`)**:
  - `New` / `Active` ⇄ `Open` · `Reviewed` ⇄ `InProgress` / `Pending` / `InReview` · `Approved` ⇄ `Closed`
  - **Pull Only สำหรับ Clash ที่เป็น `Resolved`** → เปลี่ยนสถานะประเด็นเป็น `Closed` โดยไม่ Push ค่า `Resolved` กลับไปทับ Navisworks
- **ชุดรายงานการประชุม BIM หลายอาคาร (`Export → ชุดรายงานการประชุม (.xlsx)...`)**:
  - รวบรวมประเด็น, คอมเมนต์ล่าสุด, ภาพ Thumbnail และผล Clash Tests จากหลายอาคาร / หลายไฟล์ `.nwf` ด้วย 2 ช่องทางควบคู่กัน: **Auto-Save `ClashTestSnapshots` ลง `issues.db`** และ **นำเข้าไฟล์ Clash XML (`NavisworksClashXmlReader`)**
  - หน้าต่าง **`MeetingPackForm` 4 แท็บ** (`อาคาร & แหล่งข้อมูล`, `ข้อมูลประชุม & วาระ`, `บันทึกประชุม & ผู้เข้าร่วม`, `ตัวเลือก & Export`) พร้อมเดาชื่อย่ออาคารอัตโนมัติ แก้ไขอินไลน์ และบันทึก/โหลดโปรไฟล์การประชุม (`MeetingPackProfile`)
  - ส่งออกไฟล์ **`.xlsx` 5 ชีต** (`Meeting Agenda`, `Minutes of Meeting`, `Issue Log` ต่อกันชีตเดียวแยกหัวคั่นตามอาคารพร้อมภาพขนาดย่อ, `Clash Detection` หลายอาคารพร้อมสูตร `=SUM` และ KPI Cards, `Roles Directory`)

### **v2.2.4.0** (2026-11-17) — About Dialog & Packaged Documentation
- **เพิ่มเมนู `About BIM Issue Manager...` (`เกี่ยวกับ BIM Issue Manager...`)** ในเมนู `Tools`:
  - แสดงเลขเวอร์ชันจาก Assembly, ข้อมูลผู้พัฒนา (`Developed by Best Ball` · `thanakorn.boonlar@gmail.com` คลิกได้), ข้อมูล Host / SQLite / Schema Version และโหมดจัดเก็บ + สถานะสิทธิ์เขียนของฐานข้อมูลปัจจุบัน
  - ปุ่มเปิด **คู่มือการใช้งาน PDF (ไทย / อังกฤษ)** และ **หน้าต่างอ่าน Changelog** ที่แนบมาพร้อมแพ็กเกจติดตั้ง

### **v2.2.3.0** (2026-11-17) — Safe Clash Sync Upgrade & Editor Layout Fix
- **ปรับปรุงหน้าซิงค์ข้อมูล Clash (`ClashSyncForm` & `ClashIntegrationService`) ให้ปลอดภัยและสะดวกขึ้น**:
  - เปลี่ยนทิศทางซิงค์เริ่มต้นเป็น **Pull (Clash Detective → BIM Issue Manager)** และกรอง **เฉพาะรายการที่ไม่ตรงกัน** ให้อัตโนมัติ พร้อม Checkbox เลือกซิงค์เฉพาะ `Status` / `Assignee`
  - เพิ่มปุ่มลัด **เลือกเฉพาะที่ Clash Resolved (`n`)** และแยกสีสถานะการซิงค์ชัดเจน (`Clash แก้ไขแล้ว (พร้อมดึง)`, `Clash ยังชนอยู่ (Re-opened)`, `สถานะ/ผู้รับผิดชอบต่างกัน`)
  - เพิ่มแถบคำเตือนสีส้มและหน้าต่างยืนยันซ้ำเมื่อเลือกโหมด **Push** ทับ Clash ที่เป็น `Resolved`/`Approved` และปิดโหมด Pull อัตโนมัติเมื่อฐานข้อมูลอยู่ในสถานะ Read-Only Lock
  - ปกป้อง `ClashResultStatus.Resolved`/`Approved` ใน Navisworks ไม่ให้ถูก Auto-Push เขียนทับกลับเป็น `Active` ขณะแก้ไข Issue รายตัว (`preserveResolvedClashStatus`)
- **ปรับแก้ไข UI หน้า Issue Editor (`IssueEditorForm`)**: ปรับความสูงแถวบนและระยะขอบของ `Save as Draft (unpublished)` ไม่ให้ตกขอบล่าง

### **v2.2.2.0** (2026-11-17) — Card Viewpoint Quick-Action Badge
- **ปุ่ม `View ↗` / `ดู ↗` บนมุมขวาล่างของ Thumbnail ใน Card View** (`IssueCardListBox` & `IssueManagerControl`):
  - คลิกซ้ายที่ปุ่มบน Thumbnail ของการ์ดเพื่อกระโดดไปยังมุมมองที่บันทึกไว้ใน Navisworks ได้ทันที (รองรับทั้งโหมดปกติและโหมด Read-Only) โดยไม่เปิดหน้าแก้ไข Issue ซ้อนทับ
  - ซ่อนปุ่มอัตโนมัติสำหรับ Issue ที่ยังไม่มี `ViewpointReference` และมี Fallback ไปวางมุมขวาล่างเมื่อย่อ DockPane แคบกว่า `330px` (ซ่อน Thumbnail)
  - ไม่เบียดพื้นที่ของ Level, Location, Assignee และ Due Date

### **v2.2.1.0** (2026-11-17) — Clash Test Type & Subtype Auto-Fill
- **ดึงข้อมูล `Type` และ `Subtype` ของ Clash อัตโนมัติ (`ClashIntegrationService.ResolveIssueTypeAndSubtype`)**:
  - กำหนด `Type` = `Clash` และแปลง `ClashTest.TestType` เป็น `Subtype` ให้อัตโนมัติ (`Hard` / `HardConservative` → `Hard Clash`, `Clearance` → `Clearance`, `Duplicate` → `Duplicate`, `Custom` → ชื่อ `CustomTestName`)
  - รองรับทั้งหน้าสร้างประเด็นจากผล Clash (`New issue from clash`) และการนำเข้าแบบกลุ่ม (`From Clash Detective (Batch)...`)

### **v2.2.0.0** (2026-11-16) — Shared LAN Storage & Read-Only Lock Indicator (Phase 4C-1)
- **Database Storage Mode 3 รูปแบบ** (`DatabaseStorageMode` & `DatabaseStorageResolver`):
  - **Local AppData + `.bimsync`** (ค่าเริ่มต้น): ทำงานบน SQLite ในเครื่อง ปลอดภัยจากไฟล์ล็อก 100%
  - **Shared LAN Folder ข้างไฟล์โมเดล (`<ชื่อโมเดล>.bimissues\issues.db`)**: ทีมเปิดไฟล์ `.nwf`/`.nwd` บนเซิร์ฟเวอร์ LAN แล้วเชื่อมฐานข้อมูลร่วมกันอัตโนมัติ (มี Fallback กลับไป Local หากโมเดลยังไม่ถูกบันทึก)
  - **Custom Shared Folder**: ระบุโฟลเดอร์แชร์กลางบน Server/NAS พร้อมตัวช่วยคัดลอกข้อมูลเก่า (`CopyDatabaseTo`) ทั้งฐานข้อมูล รูปภาพ และไฟล์แนบขึ้นโฟลเดอร์แชร์เมื่อสลับโหมด
- **Cloud Sync Folder Warning**: ตรวจจับพาธโฟลเดอร์ Cloud Sync (`OneDrive`, `Google Drive`, `Dropbox`, `SharePoint`, `Box`, `iCloud Drive`) อัตโนมัติและแจ้งเตือนความเสี่ยงฐานข้อมูลเสียหาย/Conflicted Copy
- **Cooperative Writer Lock (`.bimlock`) & Read-Only Mode**:
  - ตรวจสอบทั้งสิทธิ์ระดับระบบไฟล์ (NTFS Read-Only / ACL) และไฟล์ Lock ร่วมกัน (`.bimlock` พร้อม Heartbeat และหมดอายุอัตโนมัติใน 10 นาที)
  - เมื่อเพื่อนร่วมทีมกำลังถือสิทธิ์แก้ไขอยู่ หรือโฟลเดอร์เป็น Read-Only โปรแกรมจะเปิดใน **โหมดอ่านอย่างเดียว** อัตโนมัติ พร้อมแถบสถานะสีแดงบอกชื่อผู้ถือ Lock และปิดปุ่มแก้ไข/ลบ/นำเข้า/สร้างใหม่เพื่อป้องกันข้อมูลชนกัน
  - ปุ่ม **รีเฟรช / ขอสิทธิ์แก้ไข** และ **ยึดสิทธิ์แก้ไขแทน... (Force Take Over)** ในหน้า Team Sync Hub
- **SQLite LAN Safety**: เปิด `BusyTimeout = 5000 ms`, ใช้ `PRAGMA journal_mode = DELETE;` เพื่อความปลอดภัยบน SMB/UNC และเปิด Connection แบบ `ReadOnly=True` เมื่อไม่มีสิทธิ์เขียน
- **Clickable Storage Badge**: ป้ายแสดงสถานะฐานข้อมูลบน Header (คลิกเปิดหน้าจัดการ Sync & Storage ได้ทันที) และ Status Bar

---

### **v2.1.0.0** (2026-11-16) — Team Sync Package (`.bimsync`), Batch Edit, Saved Views & Report Builder
*(รวมงานพัฒนา **Phase 4A**, **Phase 4B** และ **Phase 4C-2** ไว้ในรุ่นนี้)*

#### **1. Team Sync Engine (`.bimsync` + Schema v16 — Phase 4C-2)**
- **`.bimsync` Delta Package Engine (`IssueSyncService`)**: แพ็กเกจซิงก์ข้ามเครื่องแบบ `.zip` + `sync-manifest.xml` (ป้องกัน XXE และ Path Traversal)
  - ส่งออกได้ 3 ขอบเขต: **Incremental Delta** (เฉพาะรายการเปลี่ยนแปลงหลัง Sync ล่าสุด), **Filtered Subset** (เฉพาะตัวกรองปัจจุบัน) และ **All Published** (ตัดฉบับร่าง Draft ส่วนตัวออกเสมอ)
  - เลือกแนบภาพ Snapshot PNG, เอกสารแนบอ้างอิง, Custom Field Definitions และ **Tombstones** (ประวัติการลบประเด็นข้ามเครื่อง)
- **Cross-Machine Model Matching & Auto-Renumbering**: จับคู่โมเดลด้วย `ModelKeyHash` หรือชื่อไฟล์ (พร้อมแจ้งเตือนหากเปิดต่างโมเดล) และต่อเลข `ISSUE-xxx` ลำดับสูงสุดถัดไปให้อัตโนมัติสำหรับประเด็นนำเข้าใหม่ (พร้อมบันทึก ID เดิมไว้ใน History)
- **Interactive Merge & Conflict Resolution UI (`SyncHubForm`, `SyncMergePreviewForm`)**:
  - จำแนกรายการเป็น `NewIssue`, `FastForwardUpdate`, `Conflict` และ `DeletedTombstone`
  - ตารางเปรียบเทียบ Side-by-Side Diff ระหว่างเครื่องเรากับไฟล์นำเข้า, ปุ่มจัดการ Conflict รายตัวหรือแบบเหมา (`Use Incoming` / `Keep Local` / `Merge Comments Only`)
  - ผสานคอมเมนต์ ภาพ Snapshot และไฟล์แนบแบบ **Append-only** (ไม่ลบประวัติเดิมของเครื่องปลายทาง)
  - ตาราง **Sync Watermarks (`SyncHistoryLog`)** และ `DeletedIssueTombstones` (Schema v16 + รองรับ Restore Backup v15 → v16)
  - เชื่อมเมนู **Tools → Team Sync (.bimsync)...**, **Import → .bimsync Package...** และ **Export → Export .bimsync Package...**

#### **2. Batch Operations & Saved Filter Views (Phase 4A — Schema v15)**
- **Saved Filter Views (`SavedFilterViews`)**: แถบมุมมองด่วน (`ทั้งหมด`, `วิกฤตที่ยังไม่ปิด`, `เกินกำหนด`, `ฉบับร่าง`) และปุ่ม `+ บันทึกมุมมอง...` สำหรับจำชุดตัวกรองที่ใช้บ่อย
- **Multi-Select & Floating Batch Action Bar**: ช่องติ๊กเลือกหลายประเด็น (รองรับทั้งโหมดตารางและการ์ด) พร้อมแถบ Batch Action ด้านล่างสำหรับ:
  - **แก้ไขแบบกลุ่ม (`BatchEditForm`)**: เปลี่ยน Status, Priority, Assignee, Start/Due Date, Level, Location, Issue Type/Subtype, Root Cause, Watchers และ Published Status พร้อมกันใน Transaction เดียว
  - **เผยแพร่แบบกลุ่ม (Batch Publish)** และ **ลบแบบกลุ่ม (Batch Delete)**

#### **3. Visual Print & HTML/PDF Report Builder (Phase 4B)**
- **Report Builder (`ReportBuilderForm`)**: เลือกขอบเขตประเด็น (Filtered / Checked Selected / All), รูปแบบหน้า (Detailed Cards / Compact Summary Table), แนวตั้ง/แนวนอน (Portrait / Landscape) และตัวเลือกแสดงภาพ/ข้อมูลประกอบ
- **Dual Output Engines**:
  - **WinForms Live Print Preview (`IssueReportPrintDocument`)**: พรีวิวก่อนพิมพ์หลายหน้าอัตโนมัติ (Pagination), พิมพ์ออกเครื่องพิมพ์หรือ Microsoft Print to PDF ได้ทันที
  - **HTML5 Report + Browser Save as PDF (`IssueReportHtmlBuilder`)**: สร้างรายงานหน้าเดียวแบบ Standalone พร้อมกราฟ SVG, KPI Summary, รูปภาพ Base64 และโลโก้/หัวกระดาษองค์กร (Project Name, Document Code, Prepared By, Logo) พร้อมป้องกัน HTML Injection

---

### **v2.0.0.0** (2026-11-16) — Custom Fields & Reference Attachments (Phase 3A + 3B)
- **Dynamic Custom Fields (Schema v14 — Phase 3A/3B)**:
  - หน้าจัดการฟิลด์เสริม (`CustomFieldsManagerForm`): สร้าง/แก้ไข/จัดลำดับฟิลด์ได้ 5 ชนิด (`Text`, `Number`, `Dropdown`, `Date`, `Checkbox`) และแบ่งปัน Schema ข้ามโปรเจกต์ผ่าน XML (`CustomFieldXmlService`)
  - แสดงแท็บฟิลด์เสริมแยกในหน้าสร้าง/แก้ไข (`IssueEditorForm`), บันทึกประวัติการแก้ (`CF:<ชื่อฟิลด์>`) และส่งออก/นำเข้าคอลัมน์ `CF:` ใน Excel อัตโนมัติ
- **Reference File Attachments (`IssueAttachmentService`, `IssueAttachmentsForm`)**:
  - แนบไฟล์อ้างอิงรายประเด็น (เช่น `.pdf`, `.dwg`, `.xlsx`, ภาพ ฯลฯ) สูงสุด 25 MB/ไฟล์ พร้อม Security Blocklist ป้องกันไฟล์สคริปต์/Executable (`.exe`, `.bat`, `.ps1`, `.js` ฯลฯ)
  - แสดงตัวนับจำนวนไฟล์แนบบนปุ่ม, รองรับการเลือกไฟล์รอแนบตั้งแต่ตอนสร้าง Issue ใหม่ (Pending Attachments), รวมไฟล์แนบในระบบ Backup `.bimbackup` และลบไฟล์บนดิสก์เมื่อลบประเด็น

---

### **v1.9.0.0** (2026-11-16) — Issue Coordination Fields & Issue Templates (Phase 2A + 2B)
- **Extended Coordination Schema (Schema v13 — Phase 2A)**:
  - เพิ่มฟิลด์ **Issue Type / Subtype**, **Start Date** และระบบ **Watchers** (ผู้ติดตามหลายคน) พร้อมตัวกรอง Watchers
  - ระบบ **Private Draft vs Published (`IsPublished`)**: ซ่อนฉบับร่างส่วนตัวด้วยตัวกรอง `Visibility` และเลือกซ่อน/แสดงหมุด 3D ของ Draft ได้ (`HideDraftPushpins`), รองรับการแลกเปลี่ยนผ่าน Excel, BCF 2.1 และ Backup
- **Issue Templates (`IssueTemplateService`, `TemplateManagerForm` — Phase 2B)**:
  - จัดการแม่แบบประเด็น (Starter Templates + แม่แบบที่สร้างเอง), นำเข้า/ส่งออก Template เป็น XML
  - เมนูสร้างด่วน `+ สร้างประเด็น ▾ → จากแม่แบบ` และเลือกเปลี่ยนแม่แบบได้ทันทีใน `IssueEditorForm`

---

### **v1.8.4.0** (2026-11-16) — Settings & Display Customization Overhaul (Phase 1)
- **Settings Form 2 แท็บ (`SettingsForm`)**: แยกแท็บ **Language & Date** และ **Clash & Pushpins**
- **Clash Visual Controls (`AppSettings`, `ClashHighlightService`)**: กำหนดสี Side A และ Side B ด้วย Color Picker, เลือกโหมด Isolate (`HideOthers` ซ่อนชิ้นงานอื่น หรือ `DimOthers` ทำให้ชิ้นงานอื่นโปร่งใส 50%–95%)
- **Startup Pushpin Defaults**: ตั้งค่าเปิด/ปิด 3D Pushpin ตอนเริ่มโปรแกรม และกำหนดระยะแสดงผลสูงสุด (`15m`, `30m`, `50m`, `100m`, `Unlimited`)

---

### **v1.8.0.0 – v1.8.3.0** (2026-11-16) — Interactive Viewport Pin Tool & Stabilization
- **v1.8.0.0**: ปรับระบบปักหมุด 3D เป็นแบบโต้ตอบตรงใน Navisworks Viewport (**Set / Update / Clear 3D Pin**), รองรับโหมด Pick Pin จากใน `IssueEditorForm` และการจัดการพิกัด Viewpoint
- **v1.8.1.0**: ปรับปรุง `IssuePinOverlayStore` ให้วาด Overlay, Hover Tooltip และ Filter ระยะ 3D ได้ลื่นไหลยิ่งขึ้น
- **v1.8.2.0**: แปลข้อความ UI, Clash Prompts, Status Messages และ 3D Pin Toolbars เป็น 2 ภาษา ไทย/อังกฤษ ครบทุกจุด
- **v1.8.3.0**: อัปเกรด `IssueDatabase` (Schema v12) และจัดโครงสร้างแพ็กเกจ `System.Data.SQLite.Core 1.0.119` ให้โหลด Native Interop ได้เสถียรบน x64

---

### **v1.7.0.0 – v1.7.6.0** (2026-11-16) — 3D Pushpins, Analytics Dashboard & Bilingual UI
- **v1.7.0.0 (Major Milestone)**:
  - **3D Pushpin Overlay & Pin Tool Plugins** (`BIMIssueManagerPinToolPlugin`, `BIMIssueManagerPushpinRenderPlugin`, `IssuePinOverlayStore`): วาดหมุด 3D สีตามสถานะ/ความสำคัญลงใน Viewport 3D พร้อมป้าย `ISSUE-xxx` และคลิกเลือกประเด็นจากในโมเดลได้
  - **Clash Highlight & Isolate** (`ClashHighlightService`): ไฮไลต์คู่ Clash Side A / Side B และซูมไปยังจุดชนในโมเดล
  - **Interactive Coordination Dashboard** (`DashboardForm`, `DashboardCharts`): แสดง KPI Cards, Donut Chart (Status), Bar Chart (Priority, Top Root Causes, Assignee Workload, Level Hotspots) พร้อมคลิกแท่งกราฟเพื่อ Cross-filter
  - **Bilingual Localization (TH / EN) + ปฏิทิน พ.ศ. / ค.ศ.** (`Loc`, `StringsEn`, `StringsTh`, `AppSettingsService`): ปุ่มสลับภาษา `ไทย / EN` แบบ Live Reload และบันทึกลง `settings.xml`
- **v1.7.1.0 – v1.7.6.0**: Auto-select ประเด็นที่สร้างใหม่จาก Clash context menu, ปรับปรุง `ViewpointLibrary` GUID matching และการบันทึก/อัปเดต Viewpoint และปรับ UI `SettingsForm`

---

### **v1.6.0.0** (2026-11-16) — Comments, Root Cause & Quick Inline Status
- **Comment Thread (`IssueComment`)**: ระบบสนทนา/คอมเมนต์แยกตามประเด็นพร้อมบันทึกเวลาและผู้เขียนใน SQLite
- **Root Cause & Quick Pills**: ฟิลด์ `RootCause` พร้อมตัวเลือกมาตรฐาน (Design, Constructability, Model Quality ฯลฯ), สถานะ `InProgress`, และป้าย Pill คลิกเปลี่ยน Status/Priority ได้ทันทีในแผงรายละเอียด

---

### **v1.1.0.0 – v1.5.0.0** (2026-11-15 – 2026-11-16) — Batch Importers & Responsive Card Layout
- **v1.1.0.0**: แยก `ClashIntegrationService` และเพิ่มหน้าต่าง **Batch Import from Clash Detective (`BatchClashImportForm`)** นำเข้าผล Clash ครั้งละหลายรายการพร้อมตรวจซ้ำ
- **v1.2.0.0**: เพิ่ม **Sync with Clash Detective (`ClashSyncForm`)** ซิงก์สถานะ Issue กลับไปยังผล Clash Test ใน Navisworks (เช่น New / Active / Reviewed / Approved / Resolved)
- **v1.3.0.0**: เพิ่ม **Batch Import Saved Viewpoints (`BatchViewpointImportForm`, `ViewpointIntegrationService`)** นำเข้า Saved Viewpoints จากโมเดลเป็น Issues พร้อม Snapshot อัตโนมัติ
- **v1.4.0.0**: เพิ่ม **Responsive Card View (`IssueCardListBox`)** สลับมุมมองเป็น Card เมื่อ DockPane แคบลง และปรับได้ทั้งโหมด Auto / Table / Cards
- **v1.5.0.0**: ปรับปรุง `ViewpointLibrary` ให้ตั้งชื่อโฟลเดอร์ `BIM Issue Manager/<ISSUE-0xx> · <Title>` อัตโนมัติ, อัปเดตมุมมองเดิมซ้ำได้และลบร่วมกันเมื่อลบ Issue

---

### **v1.0.0.0** (2026-11-12 – 2026-11-15) — Base MVP Release
- **Navisworks DockPane & Ribbon**: แถบเครื่องมือบน Ribbon พร้อมโลโก้และ DockPane จัดการ Issue แยกฐานข้อมูล SQLite ตามโมเดล (SHA-256 `ModelKeyHash`)
- **CRUD & Issue Numbering (`ISSUE-001`)**: สร้าง/แก้ไข/ลบ/ค้นหา/เรียง/กรองหลายเงื่อนไข (Status, Priority, Assignee, Due), Inline Grid Editing, ปรับขนาด Grid/Row, คำสั่ง `Tools ▸ Renumber issues...` และรีเซ็ตเป็น `ISSUE-001` เมื่อลบหมด
- **Clash Integration**: สร้าง Issue จาก Clash Result Context Menu พร้อมเติม Test Name ลง Description และคำนวณ Level / Grid Intersection จาก Active Grid System อัตโนมัติ
- **Viewpoints & Snapshots**: บันทึก Saved Viewpoint อัตโนมัติ, จัดการหลายภาพต่อ 1 ประเด็น (จัดลำดับภาพหลัก), หน้าต่างวาดเขียน Markup ในตัว และปุ่ม **Edit in Paint (`mspaint.exe`)** ที่เฝ้าตรวจการบันทึกไฟล์พร้อมบันทึก Audit History
- **Excel, BCF 2.1 & Backup**: Export/Import `.xlsx` (รองรับภาพแบบ `Place in cell` สำหรับ Microsoft 365 และ `Floating`), นำเข้า/ส่งออก **BCF 2.1**, ระบบ Backup/Restore `.bimbackup` และ **Standalone Setup Installer** (`BIMIssueManager-Setup.exe`)
