# BIM Issue Manager — Software Design

เอกสารนี้เป็นข้อกำหนดตั้งต้นสำหรับพัฒนา Navisworks Add-in ด้วย C# โดยยึดโปรเจกต์ปัจจุบันเป็นฐาน และแยกสิ่งที่ยืนยันแล้วออกจากสมมติฐานที่ต้องตรวจสอบระหว่างทำ prototype

สเปกของ SQLite v18 ครอบคลุมเจ้าของโมเดลและฐานข้อมูล การย้ายหรือ clone storage และการตรวจ identity เมื่อ import, restore และ recovery ดู [ระยะ 4 — Identity และขอบเขตข้อมูล](docs/phase-4-identity.md)

## 1. เป้าหมายและขอบเขต

สร้าง Add-in สำหรับจัดการ BIM issues ใน Navisworks Manage 2027 โดยเก็บข้อมูลใน SQLite ภายในเครื่อง รองรับ issue จาก clash และการสร้าง issue ด้วยตนเอง รวมถึง viewpoints, Excel, BCF, dashboard, การ assign และประวัติการเปลี่ยนแปลง

**ขอบเขตการใช้งาน:** standalone, ผู้ใช้หนึ่งคนและฐานข้อมูลในเครื่องหนึ่งชุด ไม่ใช่ระบบซิงก์หรือฐานข้อมูลร่วมหลายผู้ใช้

**สมมติฐานสำหรับ MVP**

- รุ่นเป้าหมายคือ **Navisworks Manage 2027**; ฟังก์ชัน Clash Detective ต้องตรวจสอบการมีอยู่ของ API และ license บนเครื่องจริง
- การเชื่อม clash ใน MVP คืออ่านผลจาก clash tests/results ที่มีอยู่ในเอกสาร ไม่สร้างหรือรัน clash tests อัตโนมัติ
- “Assign” หมายถึงกำหนดผู้รับผิดชอบในข้อมูล issue ภายในเครื่อง ไม่ส่งการแจ้งเตือนหรือซิงก์กับระบบภายนอก
- ไฟล์ Excel ใช้ `.xlsx`; BCF เริ่มต้นรองรับ BCF 2.1 โดยใช้ adapter เพื่อขยายเวอร์ชันภายหลัง
- Add-in แสดงหน้าต่างแบบ modeless ของ Windows Forms; ไม่ทำ custom dock pane จนกว่าจะยืนยันข้อจำกัด API และ UX

หากสมมติฐานเรื่อง clash, BCF version หรือรูปแบบหน้าต่างไม่ตรงกับการใช้งานจริง ให้ยืนยันก่อนเริ่ม implementation ของส่วนนั้น

## 2. Software Requirements

### 2.1 Functional requirements

| ID | ข้อกำหนด | เกณฑ์ยอมรับ | Checklist / สถานะ |
|---|---|---|---|
| FR-01 | เปิดหน้าต่าง Issue Manager จากเมนู Add-Ins ของ Navisworks | เรียก Add-in ได้เมื่อมีเอกสารเปิด; เมื่อไม่มีเอกสารต้องแสดงข้อความชัดเจนและไม่เกิด exception | [~] ผู้ใช้ยืนยันแท็บและหน้าต่างทำงานแล้ว; ทดสอบกรณีไม่มีเอกสารยังไม่ครบ |
| FR-02 | ผูกข้อมูลกับเอกสารโมเดล | บันทึก document identity (ชื่อ/พาธเมื่อมี และ fingerprint ที่คำนวณได้) กับ issue; แจ้งเตือนเมื่อเปิดฐานข้อมูลกับโมเดลอื่น | [~] แยกฐานข้อมูลตาม path ของโมเดลและบังคับบันทึกก่อนใช้; fingerprint/คำเตือนโมเดลไม่ตรงยังไม่มี |
| FR-03 | สร้าง แก้ไข ลบ ดู ค้นหา กรอง และเรียง issue ด้วยตนเอง | แสดงรายการ issue ด้านบนและแผงข้อมูลรายละเอียดด้านล่าง; มีแถบ View แยกอยู่เหนือแถบตัวกรองเพื่อปรับขนาด grid และความสูงแถวได้อย่างละ 3 ระดับ; ดับเบิ้ลคลิกเฉพาะภาพในคอลัมน์ Image เพื่อเปิดดูภาพแนบทั้งหมดของ issue แบบอ่านอย่างเดียว โดยแถบด้านซ้ายแสดงภาพย่อและรายละเอียด/เวลาถ่ายไว้ใต้ภาพ และคลิกเลือกภาพเพื่อดูขนาดใหญ่ด้านขวา; จับภาพมุมมอง Navisworks ปัจจุบันเพื่อแนบได้จากหน้าสร้าง/แก้ไข และจัดการภาพเดิมได้; ลากภาพขึ้น/ลงเพื่อจัดลำดับ โดยบันทึกลำดับใน SQLite และใช้ภาพแรกเป็นภาพหลักในตาราง/Excel; จัดการหัวข้อ รายละเอียด priority สถานะ ผู้รับผิดชอบ วันครบกำหนด Level, Location และ viewpoint ได้; เลือกกรอง Status/Priority/Assignee ได้หลายค่าในแต่ละตัวกรอง, ค่าภายในตัวกรองใช้ OR และตัวกรองคนละประเภทใช้ AND; เปลี่ยน Status/Priority/Assignee จากตาราง, DueDate จากปฏิทิน และ Level/Location จากตารางได้; คลิกหัวคอลัมน์เพื่อเรียงขึ้น/ลง โดยคงตัวกรอง; การลบต้องยืนยันพร้อมลบประวัติ/ภาพแนบที่เกี่ยวข้องและ saved viewpoint ของ issue ในโมเดล (ถ้าลบ viewpoint ไม่ได้ให้แจ้งเตือน) | [~] CRUD, layout รายการด้านบน/รายละเอียดด้านล่าง, capture current view จากหน้าสร้าง/แก้ไข, ค้นหา/กรองหลายค่า, เรียงตามคอลัมน์, ปรับ grid/row size, ดับเบิ้ลคลิกดูภาพ issue, จัดเรียงภาพแบบ persistent พร้อมบันทึก history และกำหนดภาพหลัก, inline dropdown/date/text editing, viewpoint, DueDate, Level และ Location มีบางส่วน; การทดสอบ persistence/UI ใน Navisworks ยังขาด |
| FR-04 | สร้าง issue จาก clash result และแนบภาพ | เลือกผล clash ที่อ่านได้ สร้าง issue ที่อ้างอิง test/result ต้นทางและป้องกันรายการซ้ำ; เติมชื่อ Clash Test (Test Name) ของผลนั้นลงใน Description อัตโนมัติ (`Clash Test: <ชื่อ test>` ตามด้วยคำอธิบายเดิมของผล clash ถ้ามี) และแก้ไขได้ในฟอร์ม; คำนวณ Level และ Grid Intersection จาก Active Grid System โดยใช้ตำแหน่ง clash (ใช้ Level property จาก clash item เป็น fallback และตัดรหัสท้ายค่าออก); แนบภาพ snapshot ของผล clash ให้อัตโนมัติ และเพิ่มภาพอื่นได้หลายภาพ | [~] มี context action/source reference/กันซ้ำ, เติม Test Name ลง Description, คำนวณ Level/Location จาก Active Grid System โดยใช้ Level property เป็น fallback, แนบ snapshot ของผล clash อัตโนมัติ และจัดการภาพ snapshot เพิ่มเติมได้; ยังต้องทดสอบกับ Clash result จริงใน Navisworks |
| FR-05 | บันทึกและเรียก viewpoint | บันทึกมุมกล้องและข้อมูลอ้างอิงของ viewpoint; กด Go To แล้ว Navisworks แสดงมุมมองที่บันทึกไว้ หากข้อมูลยังใช้ได้ | [~] สร้าง viewpoint อัตโนมัติทุกครั้งที่สร้าง issue ใหม่ (ปุ่ม `New issue` และ Create BIM Issue จาก clash) เก็บในโฟลเดอร์ `BIM Issue Manager` ของโมเดล ชื่อ `<ISSUE-0xx> · <Title>` และผูก GUID กับ issue ทันที; ปุ่ม `Save viewpoint` อัปเดต viewpoint เดิมในที่แทนการสร้างใหม่; การลบ issue จะลบ saved viewpoint ของ issue นั้นด้วย (ถ้าลบ viewpoint ไม่ได้ issue ยังถูกลบและแจ้งเตือน); ยังต้องทดสอบจริงและ Save ไฟล์โมเดลเพื่อให้ viewpoint คงอยู่ |
| FR-06 | จัดการ assignee | เลือกหรือพิมพ์ชื่อผู้รับผิดชอบ และกรองรายการตาม assignee ได้หลายชื่อพร้อมกัน รวมถึงรายการที่ยังไม่กำหนดผู้รับผิดชอบ โดยไม่ต้องมีบัญชีผู้ใช้ | [~] พิมพ์/แก้ไขและกรองหลาย assignee รวมถึง Unassigned ได้ในโค้ด; รอทดสอบใน Navisworks |
| FR-07 | เก็บประวัติ | บันทึกผู้กระทำ (ชื่อผู้ใช้เครื่อง), เวลา UTC, ชนิดการเปลี่ยนแปลง และค่าก่อน/หลังสำหรับการเปลี่ยนข้อมูลสำคัญ รวมถึงภาพที่เพิ่ม/ลบ/จัดลำดับ | [~] บันทึกการสร้าง/แก้ไขฟิลด์สำคัญ/viewpoint/ภาพและลำดับภาพ และมีหน้าต่าง History; ยังต้องทดสอบใน Navisworks |
| FR-08 | นำเข้า/ส่งออก Excel | ส่งออก issue ที่กรองอยู่เป็น `.xlsx`; ฝังภาพหลักของแต่ละ issue ลงในเซลล์คอลัมน์ `Image` โดยเลือกโหมดได้: `Place in cell` (rich value ของ Microsoft 365, ภาพอยู่ในเซลล์จริง) หรือ `Floating picture in cell` (twoCellAnchor สำหรับ Excel รุ่นเก่า); นำเข้าไฟล์ตาม template พร้อม preview, validation errors และยืนยันก่อนเขียนข้อมูล | [~] มี Export ตัวกรองปัจจุบัน, ตัวเลือกโหมดภาพในหน้าส่งออก, Place-in-Cell (metadata + richData parts) ที่เปิดด้วย Excel 365 ได้โดยไม่ต้อง repair, โหมด floating แบบ twoCellAnchor, Import preview/validation และ transaction; ยังต้องทดสอบ UI/ไฟล์กับผู้ใช้ใน Navisworks |
| FR-09 | นำเข้า/ส่งออก BCF | ส่งออก issue ที่กรองอยู่, viewpoint และ snapshot เป็น BCF 2.1; import topic พร้อมแปลง camera เป็น Saved Viewpoint, ตรวจ GUID ซ้ำ และรายงานรายการที่ข้าม/validation error | [~] มี BCF 2.1 import/export, preview, กัน topic GUID ซ้ำ, camera viewpoint และ snapshot; จำกัดการอ่าน snapshot หลัง decompress และเตือนเมื่อข้าม visibility/selection/coloring/clipping/markup ที่ไม่รองรับ; รอทดสอบกับ BCF viewer และ Navisworks จริง |
| FR-10 | Dashboard | แสดงจำนวน issue ตามสถานะ, priority, assignee และ overdue พร้อมกราฟวงกลมที่สอดคล้องกับจำนวนในตาราง; ตัวเลขสอดคล้องกับรายการที่เก็บในฐานข้อมูล | [~] มี Dashboard แสดงจำนวนพร้อมกราฟวงกลมตามสถานะ, priority, assignee และ overdue; overdue คือ DueDate ก่อนวันนี้และสถานะยังไม่ Resolved/Closed; รอทดสอบใน Navisworks |
| FR-11 | สำรองและกู้คืน | ผู้ใช้เลือกตำแหน่งสำรอง/ไฟล์ฐานข้อมูลได้; การเขียนข้อมูลใช้ transaction และไม่เขียนทับไฟล์เดิมโดยไม่ยืนยัน | [~] สำรอง SQLite และภาพแนบเป็น `.bimbackup`; กู้คืนได้เฉพาะโมเดลเดียวกัน, ตรวจ integrity และยืนยันก่อนแทนที่พร้อมสร้าง safety backup; รอทดสอบ UI ใน Navisworks |
| FR-12 | จัดการสถานะ | MVP มี `Open`, `In Progress`, `Resolved`, `Closed`; เปลี่ยนสถานะได้จาก dropdown ในตารางและการเปลี่ยนปรากฏในประวัติ | [~] เปลี่ยนสถานะได้จาก dropdown/ฟอร์ม; ฟอร์ม/Excel แสดง `In Progress` และ History บันทึก before/after; ผ่าน build และ integration check; ยังต้องทดสอบใน Navisworks |
| FR-13 | แสดง Issue ID | ตารางแสดงคอลัมน์ `ISSUE ID` เป็นคอลัมน์แรก; สร้างเลข `ISSUE-001` ต่อเนื่องตามเวลาบันทึก และไม่ใช้เลขซ้ำหลังลบ issue ขณะที่ยังมี issue อื่นอยู่ — เมื่อลบจนไม่เหลือ issue แล้ว ตัวนับจะรีเซ็ตกลับไปเริ่มที่ `ISSUE-001`; มีคำสั่ง `Tools ▸ Renumber issues...` สำหรับจัดเลขใหม่เป็น 1..N ตามลำดับการสร้างโดยไม่ต้องลบ issue (เก็บภาพ/ประวัติ/viewpoint เดิม และบันทึกประวัติการเปลี่ยนเลข) | [~] เพิ่มคอลัมน์และตัวนับถาวรใน SQLite; ตรวจ migration, การไม่ใช้เลขซ้ำ, การรีเซ็ตกลับเป็น 1 เมื่อลบหมด และการ renumber (idempotent, จัดการ unique index ระหว่างสลับเลข, next = N+1) ผ่าน harness; รอทดสอบ UI ใน Navisworks |
| FR-14 | วาดเขียนบนภาพแนบ | จากหน้าจัดการภาพ เลือกภาพเดิมแล้วแก้ไขได้ 2 ทาง: (1) หน้าวาดในตัวโปรแกรมที่ annotate ทับภาพและบันทึกเขียนทับไฟล์เดิม (ไม่สร้างภาพใหม่/ไม่ capture ซ้ำ) มีเครื่องมือปากกา เส้นตรง ลูกศร สี่เหลี่ยม วงรี ข้อความ และยางลบ พร้อมเลือกสี/ขนาดเส้น, Undo/Redo และ Clear annotations; (2) เปิดภาพด้วย Windows Paint (`mspaint.exe`) แล้วให้โปรแกรมตรวจการเปลี่ยนแปลงของไฟล์และบันทึก History อัตโนมัติ; กด Cancel/ไม่ Save ใน Paint แล้วไฟล์เดิมไม่เปลี่ยน; การจับภาพมุมมองใหม่ยังใช้ปุ่ม `Capture current view` แยกต่างหาก | [~] มี canvas วาดทับภาพเดิมพร้อมเครื่องมือครบ, เขียนทับแบบ atomic (temp + backup + rollback), ปุ่ม `Edit in Paint` พร้อมตัวเฝ้าดูไฟล์ และ History `ImageEdited`; ผ่าน build และ smoke test การเขียนทับ/เรนเดอร์รูปทรง/แจ้งเปลี่ยนแปลงจาก Paint; รอทดสอบ UI ใน Navisworks |

**Legend:** `[x]` ครบตามเกณฑ์และทดสอบยืนยันแล้ว · `[~]` มีบางส่วนหรือยังรอทดสอบ/มีช่องว่าง · `[ ]` ยังไม่เริ่ม

**ภาพรวม:** `[x]` 0 รายการ · `[~]` 14 รายการ · `[ ]` 0 รายการ

### 2.2 ข้อมูลหลัก

- **Issue:** ID ภายใน (GUID) และ Issue ID สำหรับแสดงผล (`ISSUE-001` เป็นต้น; เพิ่มตามลำดับและไม่ใช้ซ้ำ), model key, title, description, source type (`Manual`/`Clash`/`Bcf`), source reference, status, priority, assignee, created/updated UTC, due date (วันที่ตามปฏิทิน ไม่เก็บเวลา), location/level (ถ้ามี), viewpoint reference และ optional external reference.
- **Viewpoint:** ID, issue ID, camera position/direction/up, projection และ field of view เมื่อ API ให้ข้อมูลได้, clipping/visibility/selection state เฉพาะส่วนที่ API รองรับ, snapshot image (optional), created UTC.
- **Issue image:** ID, issue ID, relative file path ในโฟลเดอร์ attachments ของโมเดล, created UTC; ภาพ PNG หลายภาพต่อ issue ได้ และบันทึกการเพิ่ม/ลบใน History.
- **History entry:** ID, issue ID, action, actor, timestamp UTC, changed fields และ before/after values.
- **Document:** model key, display name, path (nullable), fingerprint, first/last seen UTC.
- **Attachment (ภายหลัง MVP หากจำเป็น):** metadata และไฟล์ที่ถูกคัดลอกเข้าโฟลเดอร์จัดเก็บของโปรเจกต์ ไม่อ้าง path ชั่วคราวจากไฟล์ BCF/Excel.

ใช้ GUID เป็น primary key ภายในและเก็บเวลาทั้งหมดเป็น UTC ในฐานข้อมูล; แปลงเป็นเวลาท้องถิ่นที่ UI เท่านั้น

### 2.3 Non-functional requirements

- **Compatibility:** .NET Framework 4.8, x64, Navisworks Manage 2027 API; ไม่คัดลอก Autodesk assemblies ไปกับ installer
- **Reliability:** schema version และ migrations; transaction สำหรับการแก้ไข/import; เปิดฐานข้อมูลไม่ได้ต้องแจ้ง path และสาเหตุ
- **Responsiveness:** หลีกเลี่ยงงานไฟล์/SQLite ขนาดใหญ่บน UI thread; การเรียก Navisworks API ต้องอยู่บน thread/context ที่ API อนุญาต
- **Data safety:** validate ข้อมูลนำเข้าก่อน commit, สำรองก่อน migration ที่มีการเปลี่ยน schema, ไม่ลบ history เมื่อแก้ issue; ลบ history และภาพแนบพร้อม issue เฉพาะเมื่อผู้ใช้ยืนยันลบ issue
- **Privacy:** เก็บข้อมูลในเครื่อง; ไม่มี telemetry หรือ network dependency ใน MVP
- **Usability:** ค้นหาและกรอง issue ได้โดยไม่ต้องเปิด dialog หลายชั้น; แสดงสถานะ validation/import ที่เข้าใจได้

### 2.4 MVP exclusions

การทำงานร่วมกันหลายผู้ใช้/ซิงก์ cloud, การแจ้งเตือน, SSO, การสร้างหรือรัน clash tests, การแนบไฟล์ทั่วไป, custom dock pane, การแก้ไขประวัติย้อนหลัง และการเชื่อมระบบ ticket ภายนอก

## 3. Architecture

### 3.1 โครงสร้างชั้น

```text
Navisworks 2027
  └─ BIMIssueManager.AddIn (entry point, command, document lifecycle)
       ├─ Presentation (WinForms: Issue list, detail, dashboard, import/export)
       ├─ Application (use cases, validation, DTOs, orchestration)
       ├─ Domain (Issue, Viewpoint, status/priority, history rules)
       ├─ Infrastructure
       │    ├─ SQLite repositories + schema migrations
       │    ├─ Navisworks adapters (document, clash, viewpoint)
       │    └─ Excel / BCF import-export adapters
       └─ Local data
            ├─ SQLite database
            └─ optional managed attachment/snapshot directory
```

### 3.2 แนวทางและขอบเขตของ component

- **Add-in entry:** ใช้ `BIMIssueManagerPlugin : CommandHandlerPlugin` ร่วมกับ `RibbonLayout` เพื่อสร้างแท็บ `BIM Issue Manager`; แท็บ `Tool add-ins 1` เป็นแท็บอัตโนมัติของ Navisworks สำหรับ `AddInPlugin` ไม่ใช่ชื่อที่กำหนดจาก `DisplayName` ของปุ่ม ให้ command ตรวจ active document, เปิด/โฟกัสหน้าต่างหลักที่มีอยู่ และจัดการปิด/เปลี่ยนเอกสารโดยไม่เปิดหน้าต่างซ้ำ
- **UI:** ใช้ Windows Forms เป็นค่าเริ่มต้นให้สอดคล้องกับ reference ในโปรเจกต์; หน้าต่าง modeless ต้องเรียก Navisworks API เฉพาะจาก UI thread ที่ API อนุญาต
- **Application services:** แยก use case เช่น `CreateIssue`, `CreateFromClash`, `SaveViewpoint`, `ImportBcf`, `ExportExcel`; UI ไม่ควรเรียก SQL หรือ Navisworks API โดยตรง
- **Navisworks adapter:** `BIMIssueManagerClashActionPlugin` ใช้ `ClashResultActionPlugin` เพื่อสร้าง issue จากผลที่เลือก; ต้องยืนยัน parent chain/GUID บนเอกสารจริง. FR-05 ใช้ `Document.SavedViewpoints` บันทึก viewpoint ในโมเดลและเก็บ GUID ใน SQLite; ต้อง Save ไฟล์โมเดลเพื่อให้ viewpoint คงอยู่หลังปิดเอกสาร. ภาพ issue ใช้ `ActiveView.GenerateImage` บน UI thread แล้วส่ง PNG ให้ image service บันทึก
- **SQLite:** repository interface อยู่ใน application/domain boundary; เริ่มด้วย SQL parameterized และ migration version table แทนการเพิ่ม ORM โดยไม่มีความจำเป็น; บันทึก History พร้อมกับการเขียน issue ใน transaction เดียวกัน
- **Excel:** ไฟล์ `.xlsx` ใช้ worksheet `Issues`. Export เรียงคอลัมน์ให้ตรงกับ issue table: `ISSUE ID`, `Image`, `Title`, `Level`, `Location`, `Status`, `Priority`, `Assignee`, `Due date`, `Source`; ตามด้วย `Description` และ `SourceReference`. Export ใช้เฉพาะรายการที่แสดงหลังกรอง และฝังภาพหลัก (ภาพแรกตามลำดับที่ผู้ใช้จัดไว้) ของแต่ละ issue ในคอลัมน์ `Image` หากมี โดยผู้ใช้เลือกโหมดได้จากหน้าต่าง `Excel image options`: (1) **Place in cell** (ค่าเริ่มต้น) เขียน rich value ตามรูปแบบ Excel 365 คือ `xl/metadata.xml`, `xl/richData/rdrichvalue.xml`, `rdrichvaluestructure.xml` (`_localImage` + `_rvRel:LocalImageIdentifier`/`CalcOrigin`), `richValueRel.xml` + rels, `rdRichValueTypes.xml` และเซลล์ `t="e" vm="N"` → ภาพถูกเก็บในเซลล์จริง (Excel 365 แสดงภาพ, Excel รุ่นเก่าจะเห็น `#VALUE!`); (2) **Floating picture in cell** ใช้ `twoCellAnchor editAs="twoCell"` พร้อมย่อภาพให้พอดีเซลล์ (คอลัมน์กว้าง 20 ตัวอักษร, แถวสูง 60 pt) และจัดกึ่งกลางเพื่อความเข้ากันได้กับ Excel ทุกเวอร์ชัน. Import map ข้อมูลตามชื่อหัวคอลัมน์ ไม่ใช้ค่า `ISSUE ID` และไม่อ่านภาพ; รองรับหัวคอลัมน์แบบเดิม (`Title`, `Description`, `Status`, `Priority`, `Assignee`, `SourceType`, `SourceReference`, `DueDate`, `Level`, `Location`) เพื่อให้ template เก่าใช้ต่อได้. วันที่ export เป็น `yyyy-MM-dd`; Status ว่างกำหนดเป็น `Open`, Priority ว่างเป็น `Normal`, SourceType/Source ว่างเป็น `Manual`; Manual ต้องไม่มี SourceReference ส่วน Clash/Bcf ต้องมี. Import ตรวจ source ซ้ำในฐานข้อมูลและในไฟล์ก่อนแสดง preview; แถว invalid และแถว Source ซ้ำถูกข้าม; Manual ซ้ำยังนำเข้าเป็น issue ใหม่ได้. ทุก issue ที่นำเข้าได้ ID ภายใน/`ISSUE ID`/เวลาใหม่และ viewpoint ต้องบันทึกแยกใน Navisworks
- **Dashboard:** เปิดจากปุ่ม `Dashboard` เป็นหน้าต่างแยก; นับทุก issue ที่บันทึกใน SQLite ไม่ขึ้นกับตัวกรองหน้าหลัก. แสดงจำนวนตามสถานะ, priority, assignee (รวม `Unassigned`) และ overdue; overdue คือ DueDate ก่อนวันที่ปัจจุบันของเครื่อง และสถานะไม่ใช่ `Resolved` หรือ `Closed`
- **Backup/restore:** ผู้ใช้เลือกตำแหน่งไฟล์ `.bimbackup`; archive รวม SQLite snapshot ที่สร้างด้วย SQLite online backup API และไฟล์ใน `attachments`. Manifest เก็บ format/schema version และ SHA-256 ของ model key (ไม่เก็บ model path); restore ตรวจ model identity, archive paths, ขนาด, schema และ `PRAGMA integrity_check` ก่อนเขียน โดยจำกัดขนาดต่อ entry 1 GiB และข้อมูลหลัง decompress รวม 4 GiB. ต้องยืนยันการแทนที่ข้อมูล และระบบสร้าง safety backup ในโฟลเดอร์ข้อมูลโมเดลก่อนสลับฐานข้อมูลกับ attachments; เมื่อสลับล้มเหลวจะ rollback หรือเก็บ recovery files พร้อมแจ้ง path
- **BCF:** import/export BCF-XML 2.1 แบบ `.bcf`; export ใช้ issue ที่แสดงหลังกรอง, แปลง camera ของ Saved Viewpoint เป็น BCF camera และแนบ issue snapshots. Import แสดง preview/validation, ใช้ topic GUID เป็น source reference กันซ้ำ, นำเข้า camera เป็น Saved Viewpoint และแนบ PNG snapshots; จำกัดข้อมูล snapshot หลัง decompress ไม่เกิน 20 MB และเตือนเมื่อข้าม selection, visibility overrides, coloring, clipping planes หรือ markup/bitmap annotations ที่ไม่รองรับ. ต้อง Save เอกสาร Navisworks หลังนำเข้า viewpoint
- **ไฟล์นำเข้า/ส่งออก:** parse และ validate แยกจากการบันทึก; แสดง preview และข้อผิดพลาดเป็นรายแถว/topic; transaction ครอบเฉพาะการบันทึกหลังผู้ใช้ยืนยัน; การอ่าน/เขียน `.xlsx` ใช้ Open XML package parts กับ `System.IO.Compression` ของ .NET โดยไม่เพิ่ม third-party Excel DLL
- **Error handling:** แสดงข้อผิดพลาดที่กู้คืนได้ใน UI พร้อมรายละเอียดที่เป็นประโยชน์; บันทึก log ในเครื่องโดยไม่บันทึกข้อมูลอ่อนไหวหรือไฟล์เต็ม

### 3.3 โครงสร้างโปรเจกต์เป้าหมาย

```text
src/
  BIMIssueManager.AddIn/       # Plugin, Navisworks bootstrap
  BIMIssueManager.Application/ # Use cases, validation, contracts
  BIMIssueManager.Domain/      # Entities, value objects, rules
  BIMIssueManager.Infrastructure/
    SQLite/
    Navisworks/
    Excel/
    Bcf/
  BIMIssueManager.UI/          # WinForms forms and view models/presenters
tests/
  BIMIssueManager.Domain.Tests/
  BIMIssueManager.Application.Tests/
  BIMIssueManager.Infrastructure.Tests/
```

เริ่มแยกโปรเจกต์เมื่อเพิ่ม dependency และทดสอบจริง; ระยะแรกสามารถคง single project แต่แยก namespace/folder ตามชั้น เพื่อลดความเสี่ยงจากการเปลี่ยนโครงสร้างเร็วเกินไป

### 3.4 Local persistence

- เก็บฐานข้อมูลแยกตามโมเดลที่ `%LOCALAPPDATA%\BIMIssueManager\<sha256-of-model-key>\issues.db`; ตัวเรียกต้องส่ง model key ที่ไม่ว่าง และชื่อโฟลเดอร์ไม่เปิดเผย path ของโมเดล
- Provider ที่เลือกคือ `System.Data.SQLite.Core` 1.0.119 สำหรับโปรเจกต์ `net48`/x64; build ปัจจุบันมี `System.Data.SQLite.dll` และ native `SQLite.Interop.dll` สำหรับ x64
- Schema version 10 มี `SchemaInfo`, `Issues`, `IssueNumber`, ตารางตัวนับ `IssueNumberSequence`, `DueDate` แบบ nullable `yyyy-MM-dd`, `Level`, `Location` และ `IssueImages.DisplayOrder`; migration v1 → v10 กำหนดเลขให้ issue เดิมตามเวลาสร้างและคงตัวนับไว้แม้ลบ issue, กำหนดลำดับเริ่มต้นตามภาพใหม่ไปเก่า และเพิ่ม index สำหรับลำดับภาพ พร้อม indexes สำหรับ source, viewpoint reference และ Issue ID
- ใช้ parameterized SQL และ transaction สำหรับการเพิ่ม/แก้ไข issue, History และ import; migration ของ DueDate, Level และ Location เก็บข้อมูลเดิมและ history ไว้
- ผู้ใช้ยืนยันว่า Add-in และ SQLite runtime เปิดหน้าต่างได้ใน Navisworks; เมนู clash action และการคงอยู่ของ GUID ยังต้องทดสอบกับเอกสาร Navisworks จริง
- ไม่ใช้ SQLite file เดียวบน network share เป็นโหมด multi-user; เป็นข้อจำกัดที่ต้องแสดงในเอกสารผู้ใช้

### 3.5 ข้อจำกัด/API ที่ต้องพิสูจน์ก่อนพัฒนาเต็ม

1. API มี `ClashResultActionPlugin` และ `ClashResult.Guid`; โค้ดใช้ GUID ของ test/result เป็น source reference แต่ยังต้องยืนยัน parent chain และ GUID ซ้ำเดิมหลังปิด/เปิดเอกสารด้วยโมเดลตัวอย่าง
2. เรียก API สำหรับเปลี่ยน/บันทึก viewpoint จาก modeless WinForms ได้อย่างปลอดภัยบน UI thread อย่างไร
3. ข้อมูลกล้อง, visibility, selection และ snapshot ที่จำเป็นสำหรับ BCF mapping มี API รองรับครบแค่ไหน
4. Navisworks 2027 ติดตั้ง .NET Framework/API assemblies และโหลด add-in ตามค่าในโปรเจกต์ปัจจุบันได้จริงหรือไม่
5. SQLite provider และไลบรารี BCF ใดทำงานกับ `net48`/x64 และอนุญาตให้ redistribute ตาม license ได้; Excel `.xlsx` ใช้ ZIP/XML ของ .NET โดยไม่เพิ่มแพ็กเกจ Excel

### 3.6 การแพ็กและติดตั้ง (installer)

- [installer/Build-Installer.ps1](./installer/Build-Installer.ps1) build add-in เป็น `Release`, รวม output เป็น `payload.zip` แล้วคอมไพล์ [installer/BIMIssueManagerSetup.cs](./installer/BIMIssueManagerSetup.cs) ด้วย `csc.exe` ของ .NET Framework ให้เป็น **Setup.exe ไฟล์เดียว** (ฝัง payload + ไอคอน) ไว้ที่ `installer/output/`
- ตัวติดตั้งตรวจหา Navisworks จาก registry `HKLM\SOFTWARE\Autodesk\Navisworks Manage\<version>\Location\Path` (เลือก version สูงสุด) และ fallback เป็น `C:\Program Files\Autodesk\Navisworks Manage 2027`; ผู้ใช้เลือกโฟลเดอร์เองได้ถ้าตรวจไม่พบ
- ติดตั้งไปที่ `<Navisworks>\Plugins\BIMIssueManager.AddIn`; ถ้ามีของเดิมจะ backup ก่อนและ rollback อัตโนมัติถ้าคัดลอกล้มเหลว; คัดลอกตัวเองเป็น `BIMIssueManagerUninstall.exe` และลงทะเบียนใน Apps & Features ชื่อ `BIM Issue Manager for Navisworks 2027`
- ต้องใช้สิทธิ์ผู้ดูแลระบบ (self-elevate ด้วย UAC); จะไม่ทำงานถ้า `Roamer.exe` เปิดอยู่ ยกเว้นระบุ `--force`; ก่อนถอนจะตรวจว่าโฟลเดอร์มีไฟล์ของ add-in จริงก่อนลบ
- ถอนแล้วเก็บฐานข้อมูลใน `%LOCALAPPDATA%\BIMIssueManager` ไว้ (ใช้ `--remove-data` เพื่อลบด้วย); log ที่ `%TEMP%\BIMIssueManagerSetup.log`
- CLI: `--silent`, `--uninstall`, `--extract=<folder>`, `--target=<path>`, `--no-registry` (สำหรับทดสอบ), `--force`, `--remove-data`
- ทดสอบอัตโนมัติแล้ว: payload ตรงกับ build output (SHA-256 ทุกไฟล์), ติดตั้ง/อัปเกรด/ถอนบนโฟลเดอร์จำลอง, ถอนจากโฟลเดอร์ที่ติดตั้ง (self-copy ไป temp), ป้องกันการลบโฟลเดอร์ที่ไม่ใช่ add-in; ส่วน registry + UAC ต้องทดสอบบนเครื่องจริง

## 4. UI Design
### 4.1 หน้าต่างหลัก: Issue Manager

```text
┌─────────────────────────────────────────────────────────────────────┐
│ BIM Issue Manager     Model: [ชื่อโมเดล]                            │
│ [New issue] [From clash] [Import Excel] [Export Excel] [Template]  │
├─────────────────────────────────────────────────────────────────────┤
│ Search [________________] Status [All v] Priority [All v]           │
│ Assignee [All v] Due [Any v]                     [Clear filters]    │
├──────────────────────────────────────────┬──────────────────────────┤
│ Issue list                                │ Issue detail             │
│ ID | Title | Status | Priority | Assignee│ Title                    │
│ ...                                      │ Description              │
│                                          │ Status / Priority         │
│                                          │ Assignee / Due date       │
│                                          │ Source / Updated          │
│                                          │ [Go to viewpoint] [Edit]  │
│                                          │ [Save viewpoint] [History]│
├──────────────────────────────────────────┴──────────────────────────┤
│ จำนวนรายการ / ผลการนำเข้าหรือส่งออก / ข้อผิดพลาด                    │
└─────────────────────────────────────────────────────────────────────┘
```

- เลือก issue แล้วแสดงรายละเอียดในแผงขวา; เปิดแก้ไขผ่าน form/modal ที่ validate ก่อนบันทึก
- สีสถานะต้องมี label/text กำกับ ไม่ใช้สีอย่างเดียว; overdue แสดงสัญลักษณ์และวันครบกำหนด
- ปุ่ม `From clash` ปิดใช้งานหรืออธิบายเหตุผลเมื่อ API/document ใช้งานไม่ได้
- Dashboard เป็นแท็บหรือหน้าต่างย่อย แสดง summary cards และกราฟแบบไม่ต้องพึ่งบริการภายนอก
- Import เปิด preview แสดงรายการใหม่/รายการซ้ำ/invalid พร้อมการเลือกว่าจะ import รายการใด; Export แสดง filter และตำแหน่งไฟล์ก่อนเริ่ม
- History แสดง timeline แบบอ่านอย่างเดียว พร้อมผู้กระทำ เวลา และค่าที่เปลี่ยน

### 4.2 หน้าสร้าง/แก้ไข issue

ฟิลด์บังคับ: `Title`, `Status`, `Priority`; ฟิลด์อื่น: `Description`, `Assignee`, `Due date`, `Source`, `Viewpoint`, `Tags` (พิจารณาเพิ่มหลัง MVP). เมื่อสร้างจาก Clash `Description` ถูกเติมด้วย `Clash Test: <ชื่อ test>` (ตามด้วยคำอธิบายของผล clash ถ้ามี) และผู้ใช้แก้ไขได้ก่อนบันทึก

**Viewpoint ของ issue (view in model):** เมื่อ issue ใหม่ถูกบันทึก ระบบสร้าง saved viewpoint ให้อัตโนมัติในโฟลเดอร์ `BIM Issue Manager` ของเอกสาร Navisworks (สร้างโฟลเดอร์เมื่อยังไม่มี ใช้ซ้ำเมื่อมีอยู่ และขยายโฟลเดอร์ให้เห็นรายการ) ผ่าน [ViewpointLibrary.cs](./Infrastructure/Viewpoints/ViewpointLibrary.cs):
- ชื่อ viewpoint = `<ISSUE-0xx> · <Title>` (ตัดบรรทัดใหม่/อักขระควบคุม และจำกัด 120 ตัวอักษร) ถ้าชื่อชนกันในโฟลเดอร์จะเติม ` (2)`, ` (3)` ต่อท้าย
- issue ที่สร้างจากปุ่ม `New issue` ใช้มุมมองปัจจุบัน (`CaptureRuntimeOverrides`); issue ที่สร้างจาก clash ใช้ `DocumentClashTests.TestsViewpointForResult` เพื่อไปที่จุดชน และ fallback เป็นมุมมองปัจจุบันถ้าไม่ได้ viewpoint
- GUID ของ viewpoint ถูกเก็บใน `Issues.ViewpointReference` ทำให้ `Go to viewpoint` ใช้ได้ทันทีโดยไม่ต้องกด `Save viewpoint`
- ถ้าสร้าง viewpoint ไม่สำเร็จ issue ยังถูกบันทึก (soft failure) และแจ้งเตือนพร้อมคำแนะนำให้ผูก viewpoint ภายหลัง; viewpoint ที่สร้างค้างจะถูกลบออก
- ปุ่ม `Save viewpoint` เปลี่ยนเป็น **อัปเดต viewpoint เดิมในที่** (`ReplaceFromCurrentView`) ชื่อและตำแหน่งในโฟลเดอร์คงเดิม ไม่สร้างตัวใหม่; การลบ issue จะลบ saved viewpoint ที่ผูกอยู่ (`ViewpointLibrary.RemoveIfPresent`) — ถ้าโมเดลไม่ได้เปิดอยู่/เอกสารไม่ตรง จะลบ issue สำเร็จแต่แจ้งเตือนให้ลบ viewpoint เองใน Navisworks

### 4.3 สถานะหน้าต่างและเอกสาร
- เปิดหน้าต่างหลักได้เพียง instance เดียวต่อ Navisworks session; เรียก command ซ้ำให้ focus หน้าต่างเดิม
- เมื่อ active document เปลี่ยน ให้แสดง model context ใหม่และเตือนก่อนปิดถ้ามีการแก้ไขที่ยังไม่บันทึก
- เมื่อปิดเอกสารหรือ Navisworks ให้ยกเลิกงานที่ยกเลิกได้ ปิด connection และไม่ทิ้ง background operation ที่ยังแตะ Navisworks API

### 4.4 UI theme และหน้าต่างที่ปรับใหม่

> [!NOTE]
> มาตรฐาน UI/UX กลางฉบับสมบูรณ์สำหรับทั้ง **Navisworks และ Revit (Desktop WinForms)** แยกจัดเก็บอย่างเป็นระบบใน [design-system/desktop/MASTER.md](./design-system/desktop/MASTER.md), [components.md](./design-system/desktop/components.md) และ [hosts/](./design-system/desktop/hosts/) (`navisworks.md`, `revit.md`, `dialogs.md`)

- ใช้ธีมเดียวจาก [Presentation/UiTheme.cs](./Presentation/UiTheme.cs): canvas `#EEF2F7`, surface ขาว, brand `#0F6CBD`, ink `#0F172A`, success `#15803D`, warning `#B45309`, danger `#B42318`; ฟอนต์ Segoe UI (9 pt body, 8.25 pt meta, 10.5 pt section, 14 pt heading)
- หน้าหลัก ([IssueManagerForm.Layout.cs](./Presentation/IssueManagerForm.Layout.cs)): header แสดงชื่อโปรแกรมและชื่อโมเดล, toolbar จัดกลุ่มด้วยเส้นคั่นและมีปุ่มหลักเดียว (`New issue`), แถบตัวกรองแบบ chip ที่แสดง `Status · All` หรือ `Status · 2` และเปลี่ยนเป็นสีแบรนด์เมื่อกรอง (chip, search box และ combo Grid/Rows สูง 30 px และ margin 12 px เท่ากัน จึงอยู่ในแนวเดียวกันเต็มแถว), ตารางแสดง Status/Priority เป็น pill, Assignee เป็น avatar+ชื่อ, Due date แดงหนาเมื่อ overdue, ช่องภาพว่างเป็นกรอบประ "No image", แผงรายละเอียดด้านล่างมีชื่อ issue + pill + แถวปุ่ม (Edit/History/Images/Save viewpoint/Go to viewpoint/Delete) ที่แสดงครบที่ความกว้างขั้นต่ำ 960 px
- Manage images ([IssueImagesForm.cs](./Presentation/IssueImagesForm.cs)): การ์ดภาพแสดง "Primary" ที่ภาพแรก, caption เหนือ preview, hint การลากเรียง, ปุ่มครบ 5 ปุ่มและ wrap ได้
- ปุ่มบำรุงรักษาอยู่ใน dropdown `Tools` (Backup… / Restore… / Renumber issues…) เพื่อให้แถบเครื่องมือหลักยังพอดีที่ความกว้างขั้นต่ำ 960 px; `Renumber issues…` จัดเลขใหม่เป็น `ISSUE-001…N` ตามลำดับการสร้าง โดยยืนยันก่อนทำและแจ้งว่าเลขที่อ้างอิงภายนอก (อีเมล/Excel/BCF) อาจชี้ไปเลขอื่น
- Drawing canvas ([IssueImageDrawingForm.cs](./Presentation/IssueImageDrawingForm.cs)): tool toggle ไฮไลต์สีแบรนด์, ปุ่มสีแบบ swatch, hint การเขียนทับ, Save/Cancel ชิดขวา
- Dashboard ([DashboardForm.cs](./Presentation/DashboardForm.cs)): KPI 5 ใบ (Total/Open/In progress/Resolved/Overdue) และ donut 3 วง (status, priority, assignee top 5 + Other) พร้อม legend; ตัวเลขยังคงนับทุก issue และกฎ overdue เดิม
- Excel image options ([ExcelImageExportOptionsForm.cs](./Presentation/ExcelImageExportOptionsForm.cs)): การ์ดตัวเลือกแบบ radio พร้อม badge `RECOMMENDED`, ไฮไลต์การ์ดที่เลือก และ hint จำนวนภาพที่จะฝัง
- โลโก้แอป: mark "B" พื้นน้ำเงิน `#0F6CBD` มุมโค้ง 24% ตัว B สีขาว ใน [Resources/](./Resources/) (`BIMIssueManagerLogo16/32/48/64/128/256.png` และ `BIMIssueManagerLogo.ico` แบบ multi-size) — ไอคอนปุ่ม Ribbon อ้างจาก layout XAML ด้วย **path สัมพัทธ์** (`Image="..\Images\BIMIssueManager16.png"`, `LargeImage="..\Images\BIMIssueManager32.png"` จาก [Images/](./Images/) ที่ copy ไปข้าง `en-US\` ใน output) แบบเดียวกับ add-in อื่น ทำให้ Navisworks resolve ตอน parse แล้วไอคอนขึ้นทันทีที่แท็บถูกสร้าง ไม่ต้องรอ runtime; `EnsureRibbonIcon` ใน [BIMIssueManagerPlugin.cs](./BIMIssueManagerPlugin.cs) (ผ่าน `ComponentManager.ItemInitialized` + retry + การหา item ตาม Id) เหลือไว้เป็น fallback จาก embedded PNG (`RibbonLogo16/32.png`) เฉพาะกรณีที่ host resolve path ไม่ได้ และตั้ง `Size=Large` + `Orientation=Vertical` ให้ไอคอนอยู่บนและข้อความอยู่ล่าง — ไฟล์ไอคอนวาดที่ขนาด slot จริง (16/32 px เพราะ `UseOriginalImageSize` เป็น false) และเว้นขอบโปร่งใส 1–3 px เพื่อไม่ให้โลโก้ชนข้อความหรือดูใหญ่เกินปุ่ม (pack URI ใช้ไม่ได้เพราะ XAML ถูก parse ก่อน assembly ถูกโหลด), เป็นไอคอนหน้าต่าง/ทาสก์บาร์ผ่าน `UiTheme.ApplyForm`, และเป็นไอคอนตัวติดตั้ง (`installer/BIMIssueManager.ico`)
- Create/Edit issue ([IssueEditorForm.cs](./Presentation/IssueEditorForm.cs)): header มีชื่อหน้าต่างและบรรทัดรอง (source หรือ `ISSUE-0xx · Source: …`), ฟิลด์ใช้ caption ตัวพิมพ์เล็กตัวหนาเหนือช่องกรอก (Title/Description เต็มความกว้าง; Status–Priority, Assignee–Due date, Level–Location อยู่คู่กัน), พื้นที่ `Views to add` พร้อม hint, footer มี hint ด้านซ้ายและ Save (primary)/Cancel ชิดขวา
- ตัวกรอง Status/Priority/Assignee: ปุ่ม chip ในแถบตัวกรองใช้ธีมเดิม และหน้าต่างเลือกค่าหลายรายการใช้ธีมเดียวกัน (header + hint "Selecting nothing shows every value.", รายการพื้นขาว, `Select all`/`Clear` ด้านซ้าย, Apply (primary)/Cancel ด้านขวา) โดยปรับความสูงตามจำนวนรายการ และปุ่มทั้งสี่สูง 30 px เท่ากันในแถวเดียว (จัดด้วย TableLayoutPanel + `UiTheme.AlignButtonRow`)
- ค่า Status/Priority ของฟอร์มสร้าง/แก้ไขถูกกำหนดหลังหน้าต่างโหลดเสร็จ (`OnLoad`) เพราะ ComboBox ที่ผูกด้วย `DataSource` จะรีเซ็ตค่าที่ตั้งไว้ก่อนสร้าง handle กลับไปเป็นรายการแรก

## 5. Development Roadmap
| Phase | ผลส่งมอบ | Definition of done |
|---|---|---|
| 0. Spike / compatibility | ทดสอบโหลด Add-in บน Navisworks Manage 2027 x64, เปิด modeless WinForms, ทดลองอ่าน clash result และจัดการ viewpoint; ยืนยัน SQLite runtime | บันทึกผล API ที่ใช้ได้/ไม่ได้และ dependency ที่รองรับ `net48`; ยืนยันข้อสมมติฐานที่มีผลกับ scope |
| 1. Foundation | ตั้งโครงสร้างชั้น, logging, SQLite connection, schema migrations, document identity | เปิด/สร้างฐานข้อมูล, migration ซ้ำได้, ตรวจโมเดลไม่ตรง และสำรองฐานข้อมูลได้ |
| 2. Issue workflow | Issue list/detail, create/edit, status, priority, assignee, search/filter, history | CRUD ผ่าน UI; การเปลี่ยนข้อมูลสำคัญสร้าง history; ข้อมูลคงอยู่หลังปิด/เปิด Navisworks |
| 3. Viewpoint + clash | บันทึก/เรียก viewpoint และสร้าง issue จาก clash result ที่เลือก; มี implementation เบื้องต้นแล้ว | ทดสอบ Save/Go To, การบันทึกโมเดล/เปิดใหม่ และการแทน viewpoint เดิม; ไม่สร้าง duplicate จาก source reference เดิม |
| 4. Exchange | Excel `.xlsx` import/export และ BCF 2.1 import/export | Excel ใช้ template `Issues`, preview/validation/transaction; BCF import มี validation; export ตรวจ schema/เนื้อหากับไฟล์ตัวอย่าง |
| 5. Dashboard + hardening | Dashboard, keyboard/usability, error paths, packaging/installer, คู่มือผู้ใช้ | ตัวเลข dashboard ตรงกับ query; ทดสอบการสำรอง/กู้คืนและติดตั้งบนเครื่องสะอาดที่มี Navisworks 2027 |

**ลำดับแนะนำ:** Phase 0 → 1 → 2 → 3 → 4 → 5. Clash action มี implementation เบื้องต้นแล้วแต่ต้องทดสอบกับเอกสารจริง; อย่าเริ่มทำ exchange เต็มรูปแบบก่อน spike เพราะรูปแบบไฟล์ยังเป็นความเสี่ยงด้านความเข้ากันได้หลัก

### 5.1 Test strategy

- Unit tests: validation, status transitions, duplicate source detection, import mapping และ dashboard aggregation
- Integration tests: SQLite migrations, transaction rollback, repository CRUD, source deduplication และ history (ผู้กระทำ, UTC, before/after)
- File contract tests: Excel `.xlsx` export/import, table-aligned headers, embedded primary issue images, import mapping by header name, DueDate แบบว่าง/ถูกต้อง/ผิดรูปแบบและ template 7 คอลัมน์เดิม, duplicate sources, invalid rows/shared strings และ BCF 2.1 fixtures รวมกรณีข้อมูลไม่ครบ/ไม่ถูกต้อง
- Manual smoke tests บน Navisworks Manage 2027 x64: ไม่มีเอกสาร, เอกสารเปิด, เปลี่ยนเอกสาร, ค้นหา/กรอง issue, History หลังสร้าง/แก้ไข/บันทึก viewpoint, Excel export ตามตัวกรอง/import พร้อม preview/cancel/confirm, ข้อมูลคงอยู่หลังปิด/เปิด, คลิกขวาผล clash/สร้างซ้ำ, viewpoint restore, ปิดโปรแกรมระหว่างหน้าต่างเปิด
- ทดสอบติดตั้งบนเครื่องสะอาดเพื่อยืนยัน add-in discovery, dependency/native runtime และการไม่ต้อง deploy Autodesk assemblies

## 6. สถานะโค้ดปัจจุบันและงานเริ่มต้น

โปรเจกต์ปัจจุบันมี [BIMIssueManagerPlugin.cs](./BIMIssueManagerPlugin.cs) สำหรับ custom Ribbon tab/หน้าต่างหลัก และ [BIMIssueManagerClashActionPlugin.cs](./BIMIssueManagerClashActionPlugin.cs) สำหรับเมนูคลิกขวาผล clash; [Domain/Issue.cs](./Domain/Issue.cs) เก็บข้อมูล issue, Issue ID สำหรับแสดงผล, DueDate และ viewpoint reference; [Domain/IssueImage.cs](./Domain/IssueImage.cs) แทน metadata ภาพแนบ; [Domain/IssueHistoryEntry.cs](./Domain/IssueHistoryEntry.cs) แทนเหตุการณ์และค่าก่อน/หลัง; [Infrastructure/SQLite/IssueDatabase.cs](./Infrastructure/SQLite/IssueDatabase.cs) จัดการ migration v1 → v10, CRUD รวมการลบ issue พร้อมประวัติ, source deduplication, Issue ID แบบลำดับ และ image metadata/order แบบ transaction; [Infrastructure/Backup/IssueBackupService.cs](./Infrastructure/Backup/IssueBackupService.cs) สร้าง/ตรวจ/กู้คืน archive สำรอง; [Infrastructure/Images/IssueImageService.cs](./Infrastructure/Images/IssueImageService.cs) จัดเก็บ PNG ในโฟลเดอร์ของโมเดลและเชื่อมกับ SQLite; [Infrastructure/Viewpoints/ViewpointLibrary.cs](./Infrastructure/Viewpoints/ViewpointLibrary.cs) สร้าง/อัปเดต saved viewpoint ของ issue ในโฟลเดอร์ `BIM Issue Manager` (สร้างโฟลเดอร์ให้อัตโนมัติ, ตั้งชื่อตาม `<ISSUE-0xx> · <Title>`, กันชื่อซ้ำ และลบ viewpoint ที่สร้างค้างเมื่อผูกกับ DB ไม่สำเร็จ); [Infrastructure/Bcf/BcfService.cs](./Infrastructure/Bcf/BcfService.cs) จัดการ BCF 2.1, XML/ZIP, validation, camera mapping และ snapshots; [Infrastructure/Excel/IssueExcelService.cs](./Infrastructure/Excel/IssueExcelService.cs) อ่าน/เขียน `.xlsx` โดย export เรียงคอลัมน์ตาม issue table และฝังภาพหลัก ส่วน import map ตามชื่อหัวคอลัมน์และรองรับ template เดิม; [Presentation/IssueManagerForm.cs](./Presentation/IssueManagerForm.cs) แสดง/กรอง issue และมีปุ่ม Dashboard/Tools (Backup/Restore/Renumber issues)/History/Delete/Save/Go To viewpoint/Manage images/Import/Export Excel/BCF/Template Excel; [Presentation/DashboardForm.cs](./Presentation/DashboardForm.cs) สรุปจำนวนตาม status/priority/assignee/overdue; [Presentation/IssueEditorForm.cs](./Presentation/IssueEditorForm.cs) ใช้สร้าง/แก้ไข issue รวมวันครบกำหนด; [Presentation/IssueImagesForm.cs](./Presentation/IssueImagesForm.cs) จับภาพ/ดู/ลบและลากเรียงภาพแนบ โดยมุมมองอ่านอย่างเดียวไม่ให้เปลี่ยนลำดับ; [Presentation/BcfImportPreviewForm.cs](./Presentation/BcfImportPreviewForm.cs) แสดง topic ที่พร้อมนำเข้า/ซ้ำ/ผิดพลาด; [Presentation/IssueHistoryForm.cs](./Presentation/IssueHistoryForm.cs) แสดงประวัติแบบอ่านอย่างเดียว; [Presentation/IssueExcelImportPreviewForm.cs](./Presentation/IssueExcelImportPreviewForm.cs) แสดงแถว Excel ที่นำเข้าได้/ซ้ำ/ผิดพลาดก่อนยืนยัน. โปรเจกต์กำหนด `net48`, x64, Navisworks 2027 API/Clash API และ `System.Data.SQLite.Core` 1.0.119

ผู้ใช้ยืนยันว่าแท็บ `BIM Issue Manager` และหน้าต่างทำงานใน Navisworks ได้แล้ว; `dotnet build` และทดสอบ migration v1 → v2/ป้องกัน source ซ้ำผ่าน. FR-05 เพิ่ม migration v3, native Saved Viewpoint, Save/Go To และนโยบายแทน viewpoint เดิม; FR-07 เพิ่ม migration v4, history สำหรับสร้าง/แก้ไข/viewpoint และหน้าต่างอ่านอย่างเดียว. FR-08 เพิ่ม Export เฉพาะผลที่กรอง, Import ตาม worksheet/header มาตรฐานพร้อม preview/validation, source deduplication และ transaction; `.xlsx` ใช้ .NET ZIP/XML ไม่มี third-party Excel DLL. Excel export ปัจจุบันเรียงคอลัมน์ตาม issue table (`ISSUE ID`, `Image`, `Title`, `Level`, `Location`, `Status`, `Priority`, `Assignee`, `Due date`, `Source`) แล้วตามด้วย `Description` และ `SourceReference`; ฝังภาพหลัก (ภาพแรกตามลำดับที่ผู้ใช้บันทึก) ต่อ issue ส่วน Image ว่างเมื่อไม่มีภาพ; import map ตามชื่อคอลัมน์, ไม่ import ISSUE ID และรองรับ template รุ่นเก่า. FR-04 เพิ่ม migration v5 สำหรับ metadata ภาพ, จับภาพหน้าจอปัจจุบันเป็น PNG ได้หลายภาพต่อ issue, preview/ลบภาพ และบันทึกการเพิ่ม/ลบใน History. FR-09 เพิ่ม migration v6 รองรับ `Bcf` source, BCF 2.1 import/export, filtered export, topic GUID deduplication, preview/validation, camera-to-Saved-Viewpoint mapping และ PNG snapshots; ยังต้องตรวจ archive กับ schema/viewer ภายนอกและทดสอบการนำเข้ากล้องใน Navisworks จริง. FR-10 เพิ่ม migration v7 สำหรับ DueDate แบบ date-only, แสดง/แก้ไขใน issue, บันทึกการเปลี่ยนแปลงใน History และรองรับคอลัมน์ท้าย Excel แบบ optional; Dashboard หน้าต่างแยกแสดงยอดรวมทุก issue ไม่ขึ้นกับตัวกรอง และนับ overdue เฉพาะ DueDate ก่อนวันนี้ที่ยังไม่ Resolved/Closed. FR-11 เพิ่มไฟล์ `.bimbackup` ที่รวม SQLite กับ attachments, ตรวจ model-key hash และ integrity ก่อน restore, สร้าง safety backup ก่อนแทนที่ และ rollback หากสลับข้อมูลไม่สำเร็จ. FR-03 เพิ่ม migration v10 สำหรับลำดับภาพถาวรและ history; ภาพใหม่แทรกไว้บนสุดเป็นภาพหลัก และ backup รุ่น v8/v9 ถูก migrate เป็น v10

ขั้นตอน implementation ถัดไป:

1. ใช้ build ล่าสุดจาก `bin\Debug\net48` (ผู้ใช้คัดลอกไปติดตั้งเอง); เลือก issue แล้วกด `Save viewpoint`; บันทึกไฟล์โมเดล จากนั้นเปลี่ยนมุมกล้องและกด `Go to viewpoint` เพื่อยืนยันการ restore
2. กด `Save viewpoint` ซ้ำกับ issue เดิม; ยืนยันว่ามุมมองเดิมถูกแทน ไม่เกิด viewpoint ซ้ำ; บันทึก ปิด และเปิดโมเดลใหม่เพื่อยืนยัน GUID
3. คลิกขวาผล Clash Detective หนึ่งรายการ เลือก `Create BIM Issue`, ตรวจ/แก้ฟอร์มแล้วบันทึก; สร้างจากผลเดิมอีกครั้งเพื่อยืนยันการกันซ้ำ
4. ทดสอบ Excel: export เมื่อมีตัวกรอง; ทดลองทั้ง `Place in cell` และ `Floating picture in cell` แล้วเปิดด้วย Excel 365 — โหมดแรกต้องเห็นภาพในเซลล์ (ไม่มี floating shape, ไม่มี repair prompt, คัดลอกเซลล์ได้ภาพ) และโหมดที่สองต้องเห็นภาพอยู่ภายในกรอบเซลล์ `Image`; ตรวจลำดับคอลัมน์ตาม issue table; import ไฟล์ export โดยไม่เปลี่ยน `ISSUE ID`, ใช้ `Excel template` สร้างไฟล์นำเข้าเปล่า, import วันที่ถูกต้อง/ผิดรูปแบบและ template รุ่นเก่า 7 คอลัมน์พร้อมแถว Source ซ้ำ; ตรวจ preview, ทดลอง Cancel แล้ว import ใหม่และยืนยัน
5. เลือก issue แล้วกด `Manage images...` → `Capture current view`; ทดสอบแนบหลายภาพ, ลากเรียงและปิด/เปิดหน้าต่างเพื่อตรวจลำดับ, ยืนยันภาพบนสุดเป็นภาพย่อ/ภาพ Excel, preview, ลบภาพ และตรวจ History/เวลา Updated; เปิด viewer ด้วยดับเบิ้ลคลิกแล้วตรวจว่าไม่สามารถเปลี่ยนลำดับได้. ทดสอบ `Edit selected image`: วาดด้วยปากกา/เส้นตรง/ลูกศร/สี่เหลี่ยม/วงรี/ข้อความ, เปลี่ยนสีและขนาด, ยางลบ, Undo/Redo, Clear annotations แล้ว Save; ตรวจว่าไฟล์เดิมถูกเขียนทับ (จำนวนภาพไม่เพิ่ม), ภาพย่อ/Excel เปลี่ยนตาม และ History มี `ImageEdited`; ทดลอง Cancel แล้วตรวจว่าไฟล์เดิมไม่เปลี่ยน. ทดสอบ `Edit in Paint`: เปิดภาพ, วาด/แก้ใน Paint แล้ว Save, กลับมาที่หน้าจอและตรวจว่าภาพย่อ/preview อัปเดตเองและ History มี `ImageEdited`; เปิด Paint แล้วปิดโดยไม่ Save ต้องไม่มีรายการ History เพิ่ม
6. ทดสอบ BCF 2.1: export เฉพาะรายการหลังกรองแล้วเปิดใน BCF viewer; ตรวจ issue, camera และภาพ; import ไฟล์ BCF ที่มีทั้ง topic ใหม่/ซ้ำ/ผิดรูปแบบ; ยืนยัน preview, camera ไปยัง Saved Viewpoint, snapshot และ Save ไฟล์ Navisworks
7. ทดสอบ History หลังสร้าง/แก้ไข issue และเปลี่ยน DueDate; เปิด Dashboard แล้วตรวจจำนวนตาม status/priority/assignee, Unassigned และ overdue (ก่อนวันนี้; ไม่รวม Resolved/Closed) โดยเทียบกับ SQLite และตรวจว่าไม่ขึ้นกับตัวกรองหน้าหลัก
8. ทดสอบ Backup ไปยังตำแหน่งที่เลือก; ตรวจว่ามี SQLite และภาพแนบ. สร้าง/แก้ไขข้อมูลหลังสำรองแล้ว Restore, ตรวจคำยืนยันและ safety backup, เปรียบเทียบภาพ/issue/history ที่กู้คืน; ทดลอง Cancel และเลือก backup ของอีกโมเดลเพื่อยืนยันว่าไม่เขียนทับ
9. ตรวจ migration จากฐานข้อมูล v8/v9 ว่ายังคงข้อมูล issue/history/ภาพเดิมและเรียงภาพเดิมตามเวลาถ่ายใหม่ไปเก่า; ตรวจ backup v8/v9 ว่า restore แล้ว schema เป็น v10 และภาพยังอยู่ตามลำดับ

