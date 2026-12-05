# Cross-System Risk Register & Future Implementation Roadmap (Web Portal ↔ Cloud ↔ Navisworks ↔ Revit)

> เอกสารสรุปความเสี่ยงจากการเชื่อมโยง 3 ระบบ (**Web Portal (`web-portal/`) ↔ Supabase + Cloudflare R2 Cloud ↔ Navisworks Add-in (`Presentation/`, `Infrastructure/`, `Domain/`) ↔ Revit Add-in (`Revit/`)**) จากการตรวจสอบโค้ดจริง ณ วันที่ 2026-12-05 พร้อมแผนพัฒนาปรับปรุง 4 เฟสสำหรับดำเนินการในอนาคต

---

## 1. สถาปัตยกรรมและจุดเชื่อมต่อปัจจุบัน

1. **Web Portal (`web-portal/`)**
   - แก้ไข/สร้างประเด็น, ปักหมุด 3D (`TrackAViewport.tsx`), ตรวจ Clash (`ClashDetectionWorkspace.tsx`), จัดการสิทธิ์/สมาชิก (`auth-rbac.ts`, `PortalProvider.tsx`)
   - ส่งออกและรับข้อมูลผ่าน `.bimsync` (`bimsync-exporter.ts`, `bimsync-parser.ts`) ขึ้น R2 + Supabase Snapshot (`cloud-issues-store.ts`, `cloud-sync-store.ts`, `web-push/route.ts`)
2. **Navisworks Add-in (`Presentation/`, `Infrastructure/`, `Domain/`)**
   - จัดการฐานข้อมูล SQLite ภายในเครื่อง (`IssueDatabase.cs`, `CurrentSchemaVersion = 21`)
   - ซิงก์ผ่าน **Cloud Sync** (`CloudSyncCoordinator.cs` + `CloudSyncClient.cs`, polling ทุก `15s`) และ/หรือ **OneDrive Sync Channel** (`OneDriveAutoSyncCoordinator`), พร้อม `IssueSyncService.cs`
3. **Revit Add-in (`Revit/`)**
   - ใช้ `IssueDatabase`, `IssueSyncService`, และ `CloudSyncCoordinator` ร่วมกับฝั่ง Desktop ผ่าน `RevitIssueManagerControl.cs`, `RevitCloudSyncDialog.cs`, และ `RevitCoordinateBridge.cs`

---

## 2. สรุปตารางความเสี่ยงทั้ง 16 รายการ (Risk Register)

| รหัส | ระดับ | หัวข้อความเสี่ยง | วงจรที่กระทบ | จุดอ้างอิงในโค้ดที่ตรวจพบ |
| :---: | :---: | :--- | :--- | :--- |
| **R11** | **P0** | แพ็กเกจ Cloud Sync ถูกมองเป็น `foreign` (`IsSameChannelPeer = false`) | Cloud → Navis / Revit | `Infrastructure/Sync/CloudSyncCoordinator.cs` (`L223–263`), `Infrastructure/Sync/IssueSyncService.cs` (`L353–356`, `L519–550`, `L689–698`, `L828–830`) |
| **R1** | **P0** | Web ส่ง `.bimsync` กลับแล้วลบ `StartDate` / `IssueSubtype` และเขียนทับ `CreatedAtUtc` | Web → Navis / Revit | `web-portal/src/lib/bimsync-exporter.ts` (`L114–141`, `L267`), `Infrastructure/Sync/IssueSyncService.cs` (`L915–928`, `L2016–2026`) |
| **R12** | **P0** | ปุ่ม Viewpoint บน Navisworks กดไม่ได้สำหรับ Issue ที่สร้างจาก Web / Revit | Web / Revit → Navis | `Presentation/IssueManagerControl.cs` (`L2036`, `L2056`, `L3389`) |
| **R2** | **P0** | `DisplayId` (`ISSUE-xxx`) ชนกันเมื่อสร้างประเด็นพร้อมกันข้ามแพลตฟอร์ม | Web ↔ Navis ↔ Revit | `web-portal/src/lib/clash-workspace.ts` (`L63–84`), `web-portal/src/lib/issue-snapshot-merge.ts` (`L32–79`), `Infrastructure/Sync/IssueSyncService.cs` (`L955–962`) |
| **R3** | **P0** | Whole-Issue LWW ทับทั้งก้อน + Clock Skew (นาฬิกาเครื่องเพี้ยน) | Web ↔ Cloud ↔ Desktop | `web-portal/src/lib/issue-snapshot-merge.ts` (`L44–77`) |
| **R4** | **P1** | Split-Brain Dual Sync: เปิด Cloud Sync พร้อม OneDrive Channel บนไฟล์เดียวกัน | Navis ↔ Revit ↔ Cloud | `Revit/Presentation/RevitIssueManagerControl.cs` (`L56–57`), `Infrastructure/Sync/CloudSyncCoordinator.cs` (`L148–367`) |
| **R5** | **P1** | ไฟล์ `.bimsync` บน Cloudflare R2 โตไม่สิ้นสุด + Orphan Objects | Cloud (R2 / Supabase) | `web-portal/src/lib/cloud-issues-store.ts` (`L67–82`), `web-portal/src/lib/cloud-sync-store.ts` (`L461–510`) |
| **R6** | **P1** | `OriginOffset` / `CoordinateMode` ไม่ซิงก์กลับ Desktop และผูกกับ Building แทน Model | Web ↔ Navis ↔ Revit | `web-portal/src/lib/coord-3d.ts` (`L18–55`), `web-portal/src/lib/bimsync-exporter.ts` (`L97`), `Infrastructure/Spatial/RevitCoordinateMath.cs` (`L621`) |
| **R7** | **P1** | ช่องโหว่ Per-Issue RBAC ฝั่ง Server + `team_directory.json` ชนกับ `project_members` | Web API ↔ Desktop Auth | `web-portal/src/app/api/cloud-sync/web-push/route.ts` (`L45`), `web-portal/src/lib/bimsync-exporter.ts` (`L289–307`), `web-portal/src/lib/cloud-sync-desktop-auth.ts` (`L264–360`) |
| **R13** | **P1** | Web Restore Camera ไม่ประยุกต์ `fov`, `up`, `isPerspective`, `sectionBox` | Navis / Revit → Web | `web-portal/src/components/TrackAViewport.tsx` (`L2103–2125`) |
| **R14** | **P1** | Web Pin เก็บ `expressId` แทน Revit `ElementId` + ชื่อ `.nwc` vs `.ifc` แมตช์ไม่ตรง | Web ↔ Revit / Navis | `web-portal/src/components/TrackAViewport.tsx` (`L2066–2080`, `handleCanvasClick`) |
| **R15** | **P1** | ความไม่สมดุลของ Draft/Published และ Delete (Tombstone) ระหว่าง Web กับ Desktop | Web ↔ Navis / Revit | `Infrastructure/Sync/IssueSyncService.cs` (`L406–424`), `Infrastructure/Sync/CloudSyncCoordinator.cs` (`L310`) |
| **R16** | **P1** | Restore Backup ใน Desktop ไม่รีเซ็ต Cloud Sync Watermark | Desktop Backup ↔ Cloud | `Infrastructure/Backup/IssueBackupService.cs`, `Infrastructure/Sync/CloudSyncCoordinator.cs` (`L278–361`) |
| **R8** | **P2** | Poison Package ค้าง Watermark — แพ็กเกจเสีย 1 ตัวบล็อกการดึงรอบถัดไปทั้งหมด | Cloud → Navis / Revit | `Infrastructure/Sync/CloudSyncCoordinator.cs` (`L180–283`) |
| **R9** | **P2** | คอขวดสเกล `issues_json` ก้อนเดียว + Polling 15s + Signed Media URL หมดอายุ | Web ↔ Supabase / R2 | `web-portal/src/lib/cloud-issues-store.ts` (`L17–30`, `L84–93`) |
| **R10** | **P2** | Client Version / Schema Drift ขาดการตรวจเวอร์ชันระหว่าง Add-in กับ Web API | Web ↔ Desktop Installer | `Infrastructure/SQLite/IssueDatabase.cs` (`L16`), `web-portal/src/lib/bimsync-exporter.ts` (`L101`) |

---

## 3. แผน Implementation Roadmap 4 เฟส

### Phase 1: ปิดจุดเสี่ยง P0 (ข้อมูลหาย, ชนกัน, และซิงก์ไม่เข้า)

#### P1.1 — `[R11]` แก้ไข Cloud Sync Peer Identity (`sameChannelPeer` & `foreign`)
- **สาเหตุ:** `CloudSyncCoordinator.cs` (`L223–228`) เรียก `AnalyzePackage(..., expectedChannelId: null)` ทำให้ `sameChannelPeer` เป็น `false` และ `foreign` เป็น `true` (`L689`) ส่งผลให้:
  1. Issue ประเภท `Clash` จาก Web ถูกลดขั้นเป็น `Manual` และล้าง `SourceReference = null` (`L828–829`)
  2. การแก้ไข `Status` / `Assignee` / `Watchers` จาก Web หรืออีกเครื่องไม่ผ่าน `sameChannelPeer` (`L519`) จึงตกเป็น `Conflict (KeepLocal)` และถูกข้ามพร้อมเลื่อน Watermark (`L263`)
  3. แพ็กเกจที่มี Comment/รูปภาพอย่างเดียว (`MergeCommentsOnly`) ถูก `L696` โยน Exception (`"Cross-model merge can import new issues only"`)
- **แนวทางแก้ไข:**
  1. สร้าง Deterministic Cloud Channel GUID จาก `projectId + buildingId` (เช่น `ContentIdentity.Id("cloud-building", projectId, buildingId)` ฝั่ง C# และ `ensureGuid(...)` ฝั่ง `bimsync-exporter.ts`) ใส่ใน `<ChannelId>` ของ Manifest ที่มาจาก Cloud Sync
  2. ใน `CloudSyncCoordinator.cs`: คำนวณ `cloudChannelId` จาก `_binding.ProjectId` และ `_binding.BuildingId` แล้วส่งเข้า `_syncService.AnalyzePackage(..., expectedChannelId: cloudChannelId)`
  3. ตรวจสอบ `Cross-model` guard ให้แยกกรณี **Cloud Sync แชร์โปรเจกต์/อาคารเดียวกัน** ออกจาก **นำเข้าไฟล์ `.bimsync` ข้ามโปรเจกต์โดย Manual** อย่างชัดเจน
- **ไฟล์ที่เกี่ยวข้อง:** `Infrastructure/Sync/CloudSyncCoordinator.cs`, `Infrastructure/Sync/IssueSyncService.cs`, `web-portal/src/lib/bimsync-exporter.ts`, `web-portal/src/lib/bimsync-parser.ts`
- **การทดสอบ:** ทดสอบ `Web (สร้าง Clash Issue) → Desktop Pull` ต้องยังคง `SourceType = Clash` และ `SourceReference` ครบ; ทดสอบ `Web แก้ Status / Comment / รูป After → Desktop Cloud Pull` ต้อง Fast-Forward สำเร็จโดยไม่ throw `InvalidDataException`

#### P1.2 — `[R1]` แก้ไข Round-Trip Data Loss (Preserve Desktop Fields)
- **สาเหตุ:** `BimIssueModel` และ `bimsync-exporter.ts` ไม่มีฟิลด์ `StartDate`, `IssueSubtype`, `ClosedBy`, `ClosedAtUtc`, `ViewpointReference`, `CustomFieldValues` และเขียน `<CreatedAtUtc>` ด้วย `iss.updatedAtUtc` (`L267`) ส่วนฝั่ง Desktop (`IssueSyncService.cs` `L915–928`) เขียนทับค่าเหล่านั้นทันทีเมื่อ `ApplyIncoming`
- **แนวทางแก้ไข:**
  1. เพิ่มฟิลด์ที่ขาดใน `BimIssueModel` (`web-portal/src/lib/types.ts`), อ่านเก็บใน `bimsync-parser.ts`, และส่งคืนครบใน `bimsync-exporter.ts` (รวมถึงแยก `iss.createdAtUtc` จริงออกจาก `iss.updatedAtUtc`)
  2. ใน `Infrastructure/Sync/IssueSyncService.cs`: เพิ่ม Presence Flags (`HasStartDate`, `HasIssueSubtype`, `HasClosedMetadata`, `HasViewpoint`, `HasDueDate`, `HasRootCause`) ทำนองเดียวกับ `HasWatchers` (`L2020`) — ถ้า Element ไม่ได้ถูกส่งมาในแพ็กเกจให้คงค่าเดิมใน SQLite
- **ไฟล์ที่เกี่ยวข้อง:** `web-portal/src/lib/types.ts`, `web-portal/src/lib/bimsync-parser.ts`, `web-portal/src/lib/bimsync-exporter.ts`, `Infrastructure/Sync/IssueSyncService.cs`
- **การทดสอบ:** Round-trip `Desktop → Web (แก้ Status) → Desktop` ยืนยันว่า `CreatedAtUtc`, `StartDate`, `IssueSubtype`, `CustomFieldValues`, `ViewpointReference` ไม่เปลี่ยนแปลงหรือสูญหาย

#### P1.3 — `[R12]` รองรับ Viewpoint / Camera Fallback บน Navisworks สำหรับประเด็นจาก Web และ Revit
- **สาเหตุ:** ใน `Presentation/IssueManagerControl.cs` (`L2036`, `L2056`, `L3389`) ปุ่มและสถานะ Viewpoint ตรวจสอบเฉพาะ `!string.IsNullOrWhiteSpace(issue.ViewpointReference)` ทั้งที่ประเด็นจาก Web/Revit ใช้ `CameraPose` + `PinMetersX/Y/Z`
- **แนวทางแก้ไข:**
  1. เปลี่ยนเงื่อนไขเปิดใช้งาน `Go to Viewpoint` / Badge เป็น: มี `ViewpointReference` **หรือ** `(CameraPose != null && CameraPose.IsValid())` **หรือ** `(PinMetersX.HasValue && PinMetersY.HasValue)`
  2. เมื่อกดเปิดมุมมองบนประเด็นที่ยังไม่มี Saved Viewpoint ให้ใช้ `CameraPose` (หรือคำนวณมุมมองรอบ `PinMeters`) บินกล้องใน Navisworks พร้อมแปลงพิกัดจาก Shared/ProjectInternal Meters กลับเป็น Navisworks document units
- **ไฟล์ที่เกี่ยวข้อง:** `Presentation/IssueManagerControl.cs`, `Infrastructure/Spatial/NavisworksSpatialExtractor.cs`
- **การทดสอบ:** สร้าง Issue จาก Web และ Revit ซิงก์เข้า Navisworks แล้วกด Focus / Go to Viewpoint ได้โดยปุ่มไม่ Disabled และกล้องหันถูกตำแหน่ง

#### P1.4 — `[R2]` ระบบจัดสรร `DisplayId` (`ISSUE-xxx`) ส่วนกลางบน Cloud
- **สาเหตุ:** Web (`clash-workspace.ts` `L63–84`) และ Desktop คำนวณ `max + 1` แยกกันในเครื่องตนเอง เมื่อสร้าง Issue พร้อมกันจะได้ `DisplayId` ซ้ำกันบน UUID คนละตัว
- **แนวทางแก้ไข:**
  1. เพิ่มคอลัมน์ `next_issue_number` และ/หรือตาราง `cloud_building_issue_numbers` ใน Supabase (และ Local Dev Store)
  2. เมื่อมี `NewIssue` ถูก push ขึ้น Cloud ให้ Server ตรวจจับเลขที่ซ้ำกันและจัดสรรเลขใหม่อย่างเป็น Atomic พร้อมส่ง mapping กลับใน sync response
  3. ปรับ `IssueSyncService.cs` (`L955–962`) ให้ยอมรับการอัปเดต `IssueNumber` ตามเลขทางการจาก Cloud
- **ไฟล์ที่เกี่ยวข้อง:** `web-portal/src/lib/cloud-issues-store.ts`, `web-portal/src/lib/cloud-sync-store.ts`, `web-portal/src/lib/clash-workspace.ts`, `Infrastructure/Sync/IssueSyncService.cs`

#### P1.5 — `[R3]` Field-Level Merge + Server Clock Guard
- **สาเหตุ:** `issue-snapshot-merge.ts` (`L44–77`) ตัดสินด้วย `Date.parse(next.updatedAtUtc) >= Date.parse(previous.updatedAtUtc)` แล้วหยิบ `winner` ทับทั้ง Object (Last-Write-Wins ระดับ Issue)
- **แนวทางแก้ไข:**
  1. ใช้ `<History>` (`<Change field="..." />`) รวมกับ timestamp รายฟิลด์ในการ Merge บน `issue-snapshot-merge.ts` เพื่อให้แก้คนละฟิลด์พร้อมกัน (เช่น Navis แก้ `Title` + Web แก้ `Status`) ไม่ทับกันหาย
  2. บันทึก `server_received_at_utc` เมื่อรับแพ็กเกจ เพื่อใช้เป็นตัวถ่วงหากนาฬิกาเครื่อง Client คลาดเคลื่อนเกิน threshold
  3. บน Desktop เมื่อ `runResult.ConflictsDeferred > 0` ให้แจ้งเตือน Badge/Popover ให้ผู้ใช้เปิดตรวจสอบ Conflict ทันที
- **ไฟล์ที่เกี่ยวข้อง:** `web-portal/src/lib/issue-snapshot-merge.ts`, `Infrastructure/Sync/CloudSyncCoordinator.cs`, `Presentation/SyncHubForm.cs`, `Revit/Presentation/RevitIssueManagerControl.cs`

---

### Phase 2: ป้องกัน Dual Sync, RBAC ฝั่ง Server และเสถียรภาพ 3D / Workflow (P1)

#### P2.1 — `[R4]` ป้องกัน Dual Auto-Sync (`Cloud Sync` vs `OneDrive Channel`)
- **สาเหตุ:** ทั้ง Navisworks และ Revit สามารถเปิด Auto-Sync 2 ตัวพร้อมกันบน SQLite ไฟล์เดียวกันได้
- **แนวทางแก้ไข:** บังคับ Mutual Exclusion ของ Auto-Sync ใน `SyncHubForm.cs`, `RevitIssueManagerControl.cs`, และ `RevitCloudSyncDialog.cs` — หากเชื่อม Cloud Sync แบบ Auto-Sync อยู่ ให้ปิด/เตือนการเปิด OneDrive Auto-Sync พร้อมกัน (และกลับกัน)

#### P2.2 — `[R7]` Per-Issue RBAC ฝั่ง Server & Unified Team Directory
- **สาเหตุ:** `web-push/route.ts` ตรวจแค่ `minRole: "writer"` ระดับโปรเจกต์ และ `bimsync-exporter.ts` ยังฝัง `team_directory.json` จาก `project.teamMembers` กลับเข้าไป
- **แนวทางแก้ไข:**
  1. เพิ่ม Server-side Per-Issue validation ก่อน accept delta จาก Web/Desktop: ตรวจว่าเป็น Admin หรือ Assignee/Watcher ตาม Action (Status/Assignee/Watchers/Delete/Reply) และตรวจ `isSuspended` แบบ Real-time จาก Supabase
  2. ให้ Supabase `project_members` เป็น Single Source of Truth — หยุดไม่ให้ non-Admin package เขียนทับ `team_directory.json`

#### P2.3 — `[R6]` ผูก `OriginOffset` กับ Model รายไฟล์ และตรวจ `CoordinateMode` ตอนเชื่อมต่อ
- **แนวทางแก้ไข:**
  1. ย้าย `OriginOffset` จาก Building-level ไปรองรับระดับ `FederatedModelEntry` / `cloud_models` (fallback เป็น building offset เพื่อ Backward Compatibility)
  2. ตรวจสอบ `CoordinateMode` (`Shared` vs `ProjectInternal`) ใน `CloudSyncCoordinator` / `CloudProjectPickerControl` ตอน Connect หากไม่ตรงกับอาคารให้เตือนผู้ใช้ทันที

#### P2.4 — `[R13]` Restore Camera ครบทุกพารามิเตอร์บน Web 3D (`fov`, `up`, `isPerspective`, `sectionBox`)
- **สาเหตุ:** `TrackAViewport.tsx` (`L2103–2125`) ใช้แค่ `posX/Y/Z` และ `dirX/Y/Z * 6.0`
- **แนวทางแก้ไข:** อัปเดต `handleRestoreNavisCamera` ให้ใช้ `camPose.fov`, จัด `camera.up` (แปลงจาก Z-Up เป็น Y-Up ด้วย `coord-3d.ts` rotation), และหากมี `camPose.sectionBox` ให้เปิด Section Box ตามขอบเขตนั้นทันที

#### P2.5 — `[R14]` Element Identity & Cross-Format Name Matching (`.nwc` ↔ `.ifc`)
- **สาเหตุ:** `TrackAViewport.tsx` fallback เก็บ `expressId` เมื่อไม่มี `revitElementId` และใช้ `.includes()` ใน Focus lookup (`L2075–2076`)
- **แนวทางแก้ไข:**
  1. แยกเก็บหรือติด Tag เมื่อ Reference มาจาก IFC `expressId` เพื่อป้องกันไม่ให้ Revit ไปไฮไลต์ Element ผิดตัวเมื่อ ID บังเอิญตรงกัน
  2. เปลี่ยน Focus lookup ใน `TrackAViewport.tsx` (`L2075–2076`) ให้ใช้ `clashModelMatches(...)` จาก `clash-dedup.ts` (เช่นเดียวกับระบบ Clash)

#### P2.6 — `[R15]` & `[R16]` Lifecycle Parity (`Draft/Publish`, `Delete Tombstone`) และ Backup Watermark Reset
- **แนวทางแก้ไข:**
  1. เพิ่มสิทธิ์/UI สำหรับ `Delete Issue` (สร้าง Tombstone) และตัวบ่งชี้ `Draft / Publish` บน Web Portal สำหรับ Project Admin
  2. ใน `IssueBackupService.cs` / `BackupRestore` flow: เมื่อ Restore ฐานข้อมูลย้อนหลัง ให้ล้างหรือตั้งค่า `LastPullWatermarkUtc` / `LastPushWatermarkUtc` บน `CloudSyncBinding` ใหม่พร้อมแจ้งเตือนผู้ใช้ก่อน Auto-Sync รอบถัดไป

---

### Phase 3: Storage Lifecycle & Reliability (P1–P2)

#### P3.1 — `[R5]` Content-Addressed Media + R2 Compaction & Lifecycle Rules
- **แนวทางแก้ไข:**
  1. เก็บไฟล์รูป/แนบแยกตาม Content Hash บน R2 (`media/<projectId>/<sha256>`) เพื่อไม่ต้องพึ่งพา `.bimsync` ZIP เก่าในการอ่านรูป
  2. เพิ่ม Background Compaction บน Cloud: เมื่อ Snapshot ล่าสุดรวมสถานะและ Media Pointer ครบแล้ว สามารถลบไฟล์ `.bimsync` delta เก่าที่หมดอายุตามนโยบายเก็บข้อมูล
  3. ตั้ง Cloudflare R2 Object Lifecycle Policy ลบไฟล์ presigned ที่ไม่ถูก commit ภายใน 24 ชั่วโมง

#### P3.2 — `[R8]` Quarantine สำหรับ Poison Packages ใน `CloudSyncCoordinator.cs`
- **สาเหตุ:** แพ็กเกจที่เสียหายถาวรทำให้ `watermarkTracker` หยุดไม่ขยับ (`L267`) และวนพยายามโหลดซ้ำทุก 15 วินาทีตลอดไป
- **แนวทางแก้ไข:** เก็บ Retry Counter ต่อ `PackageId` บน SQLite/Settings — หากล้มเหลวด้วย Error ถาวร (เช่น `404` หรือ XML Corrupt) เกิน 3 ครั้ง ให้ย้ายเข้าสถานะ Quarantine แจ้ง Alert บน `SyncHubForm` / `RevitIssueManagerControl` และปล่อยให้ Watermark เดินต่อสำหรับแพ็กเกจใหม่

---

### Phase 4: High-Scale Architecture & Protocol Safety (P2)

#### P4.1 — `[R9]` Relational Cloud Issue Tables + Supabase Realtime + Signed Media Auto-Retry
- **แนวทางแก้ไข:**
  1. แยก `issues_json` ก้อนเดียวใน `cloud_building_issue_snapshots` เป็น Relational Tables (`cloud_issues`, `cloud_issue_timeline`, `cloud_issue_media`) เพื่อลด CAS contention และรองรับ 3,000+ ประเด็น/อาคาร
  2. ใช้ **Supabase Realtime** เพื่อแจ้งเตือน `@Mention` / Status เปลี่ยนแปลงทันที (ลด Latency จาก 15 วินาทีเหลือ Real-time)
  3. เพิ่ม Error Handler ใน `issueMediaSource` / UI `<img>` สำหรับ auto-refresh Signed URL เมื่อหมดอายุ (ลดปัญหาหน้าเว็บเปิดค้างไว้นานแล้วรูปแตก)

#### P4.2 — `[R10]` Client Version & Schema Handshake
- **แนวทางแก้ไข:**
  1. ให้ `CloudSyncClient.cs` ส่ง Header `X-BIM-Client-Version` และ `X-BIM-Schema-Version` (`IssueDatabase.CurrentSchemaVersion`)
  2. ให้ `/api/cloud-sync/ping` ส่ง `minSupportedClientVersion` และ `latestClientVersion` กลับมาแสดงแบนเนอร์แนะนำอัปเดต Add-in เมื่อเวอร์ชันล้าสมัย

---

## 4. ลำดับการดำเนินการที่แนะนำ (Action Checklist)

- [x] **P0-1 (`R11`)**: แก้ `CloudSyncCoordinator` + `bimsync-exporter` ให้แพ็กเกจ Cloud Sync บนโปรเจกต์/อาคารเดียวกันใช้ `ChannelId` เดียวกัน (`sameChannelPeer = true`)
- [x] **P0-2 (`R1`)**: รักษา `StartDate`, `IssueSubtype`, `CreatedAtUtc`, `CustomFieldValues`, `ViewpointReference` ครบทั้ง Round-trip Web ↔ Desktop
- [x] **P0-3 (`R12`)**: รองรับ `CameraPose` / `PinMeters` Fallback บนปุ่ม Go to Viewpoint ของ Navisworks
- [x] **P0-4 (`R2`)**: จัดสรร `DisplayId` กลางบน Supabase ป้องกันเลข Issue ชนกัน
- [x] **P0-5 (`R3`)**: เปลี่ยน Merge เป็น Field-level + Server Clock Guard
- [x] **P1-1 (`R4`)**: ป้องกันการเปิด Dual Auto-Sync (Cloud + OneDrive) พร้อมกัน
- [x] **P1-2 (`R7`)**: เพิ่ม Server-side Per-Issue RBAC + ตรวจ `isSuspended` และยก `project_members` เป็น Source of Truth เดียว
- [x] **P1-3 (`R13`, `R14`, `R6`)**: ปรับ Web Camera Restore (`fov`/`up`/`sectionBox`), แยก IFC `expressId` vs Revit ID, ใช้ `clashModelMatches` ใน Focus, ผูก `OriginOffset` รายโมเดล
- [x] **P1-4 (`R15`, `R16`)**: จัดการ Draft/Delete Parity และรีเซ็ต Watermark หลัง Backup Restore
- [x] **P2-1 (`R5`, `R8`)**: ทำ R2 Content-Addressed Media + Compaction และ Poison Package Quarantine
- [ ] **P2-2 (`R9`, `R10`)**: ย้ายสู่ Relational Tables + Supabase Realtime + Client Version Handshake

---

## 5. คำสั่งตรวจยืนยันมาตรฐานหลังแก้ไขแต่ละเฟส

- **Desktop (Navisworks + Revit + Regression Tests):**
  - `dotnet build BIMIssueManager.AddIn.csproj`
  - `dotnet build Revit\BIMIssueManager.Revit.csproj`
  - `dotnet run --project tests\BIMIssueManager.RegressionTests\BIMIssueManager.RegressionTests.csproj -- pure`
  - `dotnet run --project tests\BIMIssueManager.RegressionTests\BIMIssueManager.RegressionTests.csproj -- sqlite`
  - `dotnet run --project tests\BIMIssueManager.RegressionTests\BIMIssueManager.RegressionTests.csproj -- files`
- **Web Portal:**
  - `Set-Location web-portal; npm.cmd test`
  - `Set-Location web-portal; npx.cmd tsc --noEmit --incremental false`
- **Knowledge Graph:**
  - `graphify update .`
