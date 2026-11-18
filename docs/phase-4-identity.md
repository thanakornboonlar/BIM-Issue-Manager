# ระยะ 4 — Identity และขอบเขตข้อมูล

## บัญชี identity และจุดตรวจ

| ข้อมูล | ก่อนระยะ 4 | ผู้สร้าง รูปแบบที่จัดเก็บ และกติกาหลังระยะ 4 |
|---|---|---|
| โมเดล | ที่อยู่ไฟล์ใช้เลือกโฟลเดอร์ข้อมูล | writer สร้าง ModelId แบบ GUID เมื่อสร้างหรือรับฐานเดิม เก็บใน DatabaseOwner คู่กับ SHA-256 ของ path ปัจจุบัน ตรวจทั้งคู่เมื่อเปิดฐาน การ rebind เก็บ ModelId เดิม |
| ฐานและ storage | ตำแหน่ง issues.db และโฟลเดอร์ attachments | writer สร้าง DatabaseId และเก็บ hash ของ path ฐานใน DatabaseOwner มี owner ได้หนึ่งแถวต่อฐาน ทุก write เปิดผ่าน operation lock และอ่าน metadata ใหม่ การวางไฟล์ SQLite ที่คัดลอกลงโฟลเดอร์อื่นทำให้เปิดไม่ได้ |
| Issue | GUID เป็น primary key แต่บาง import ใช้ GUID ที่ลบไปแล้วได้ | GUID ใน Issues และ DeletedIssueTombstones ระบุรายการตลอดอายุ ตัวเลข IssueNumber และ ISSUE-xxx ใช้แสดงผลเฉพาะฐาน หลังลบ trigger ตรวจทั้ง GUID และคู่ source type/reference ที่มีอยู่ |
| Manual และ Excel | Manual สร้าง GUID เมื่อสร้าง issue ส่วน Excel retry ผูกกับ bytes ทั้ง workbook และเลขแถว | Excel ที่ส่งออกจากหน้าจอมี Issue GUID, Model GUID, Database GUID การคัดลอกไฟล์หรือสลับแถวคง GUID เดิม ส่วน workbook ที่ไม่มีคอลัมน์เหล่านี้ใช้ hash ของชื่อคอลัมน์และค่า พร้อมลำดับในกลุ่มแถวที่เหมือนกัน ข้ามคอลัมน์รูปกับเลขแสดงผล เมื่อพบ ID จาก workbook เดิมแบบระยะ 3 ให้ใช้ ID เดิมก่อน แถวที่แก้ค่าและไม่มี GUID อาจเป็นรายการใหม่ |
| Clash | มี test/item GUID และมีชื่อ key เก่าสำหรับ group | ภายใน owner เดียวกัน ใช้ Clash/test-guid/result-guid หรือ ClashGroup/test-guid/group-guid ทั้ง context และ batch ใช้ตัวสร้างเดียวกัน GUID รูปแบบ D ตัวเล็ก อ่าน alias แบบเดิม ตัวทดสอบที่ duplicate/rerun แล้วให้ GUID ใหม่จะเป็นคนละรายการ |
| BCF | Topic GUID และ receipt ระยะ 3 ป้องกัน retry หลายขั้น | BCF 2.1 ใช้ topic GUID ภายในฐานเป้าหมาย สร้าง issue GUID ตาม namespace ที่คงไว้จากระยะ 3 ตรวจ topic ซ้ำและ digest ของไฟล์ในโฟลเดอร์ topic ใน BcfTopics ก่อนเติม issue/comment/snapshot/camera ที่ยังขาด กรณีเนื้อหาเปลี่ยนใช้การตรวจ conflict |
| Sync | ใช้ model path hash หรือชื่อที่คล้ายกันใน preview และมี per-item receipts | ผู้ส่งสร้าง PackageId ใน manifest v2 ระบุ ModelId, DatabaseId และ target scope ผู้รับบันทึก SHA-256 ของ archive ใน SyncPackages ส่วน receipt ในประวัติแยกตาม package และ issue GUID package เดิมที่ bytes เปลี่ยนถือเป็น conflict การรับ package ต่าง owner ต้องยืนยัน และรับได้เฉพาะรายการใหม่หรือการเติมขั้นที่ค้างจาก package เดิม |
| Media | GUID, owner issue และ relative path แต่บาง retry ข้ามไฟล์ที่มีอยู่ | GUID ภายในตารางภาพหรือไฟล์แนบ ผูกกับ issue GUID และ path ที่ service สร้าง รูปใช้ images/issue-guid/image-guid.png ไฟล์แนบใช้ files/issue-guid/attachment-guid.ext ตรวจ owner, path และเนื้อหาเมื่อ retry ที่มี ID แล้ว |
| Saved Viewpoint | reference เป็น GUID ใน document และ journal ใช้ model path hash | GUID ภายใน document เป็นคนละ identity กับ issue ตาราง OwnedViewpoints บันทึกคู่ issue GUID กับ GUID ที่ add-in สร้างได้สำเร็จ reference เดิมและ viewpoint ที่ผู้ใช้สร้างยังเปิดดูได้ การลบหรือแทนที่ตรวจ owner และผู้ใช้อื่นที่อ้าง GUID ก่อน |
| Recovery | operation GUID, writer session และข้อมูลของขั้นที่ค้าง | media journal ผูก DatabaseId และ storage hash ส่วน document journal เพิ่ม model hash, issue, old/new GUID และ operation GUID การกู้ storage ตรวจ marker กับ metadata ของฐานที่เกี่ยวข้อง writer ใหม่กู้ต่อได้เมื่อ scope ตรง การพบ journal ต่าง scope หรือหลักฐานเก่าไม่เพียงพอจะเก็บไฟล์ไว้ |
| Backup | format 1 มี schema, path hash และจำนวนไฟล์ | format 2 เก็บ model/database GUID, schema, เวลาสร้าง UTC และ digest ครอบคลุมชื่อและ bytes ของ SQLite กับ attachments ตรวจ archive และ SQLite ในพื้นที่ staging ก่อนสลับ live data ภายใต้ writer lock |
| Tombstone | เก็บ issue GUID เลขแสดงผล และเวลาลบ | v18 เพิ่ม origin model/database และ source type/reference ลบจาก sync ได้เมื่อยืนยัน origin และผู้ใช้เลือกการลบ การ restore คืนทั้ง tombstones และตัวนับจาก backup ส่วน clone คง origin ของ tombstone เดิม |

## Canonicalization และ compatibility

- Windows path ผ่าน GetFullPath แล้วจัดการ trailing separator, case แบบ invariant และ drive mapping ที่ Windows รายงานผ่าน WNetGetConnection ใช้ UTF-8 และ SHA-256 ของ path ที่ normalize แล้ว ชื่อที่แสดงและชื่อไฟล์อย่างเดียวใช้เป็นหลักฐาน ownership ไม่ได้ shared storage ต้องใช้ saved model ส่วน custom storage บน network ต้องเปิดโมเดลผ่าน network location เช่นกัน
- ContentIdentity v1 ใช้ namespace และ field ที่มี length prefix, UTF-8, Unicode NFC และ LF โดยเก็บ case ของเนื้อหา ใช้ 16 bytes แรกของ SHA-256 กับ .NET Guid(byte[]) ตัวอย่าง namespace `vector` และ fields `é`, `a\nb` ให้ GUID `2b61d441-fffd-fe40-85fb-2f4a63b51511` ส่วน ID/receipt จากระยะ 3 คง encoding เดิมโดยตรวจอักขระคั่นก่อนสร้าง
- Migration v17 → v18 อยู่ใน transaction เดียวกับ runner เดิม ตรวจ writer fence ก่อน commit และปรับ source GUID ที่อ่านได้ให้เป็นรูปแบบกลาง ความขัดแย้งกับ unique index ทำให้ rollback ฐาน legacy ที่มี journal ค้างหรือ sibling NWF/NWD ที่อ้างโฟลเดอร์เดียวกันอย่างกำกวมต้องสะสางหลักฐานก่อน adoption ฐานเดิมไม่มี persistent GUID จึงพิสูจน์เจ้าของได้เท่าที่ตำแหน่งและหลักฐานที่เหลืออนุญาต
- Backup format 1 ของ schema v8–v17 ต้องมี model path hash ที่ตรงและผ่านการตรวจโครงสร้าง SQLite และ media reference ใน staging ข้อมูลเก่าไม่มี checksum และ tombstone จากก่อน v18 ไม่มี source reference ย้อนหลัง Backup format 2 ของฐานที่ย้าย storage หรือ rebind ใช้ได้เมื่อ owner GUID ทั้งสองตรง
- ข้อมูล BCF ที่นำเข้าก่อน v18 ไม่มี digest ต้นฉบับสำหรับพิสูจน์เนื้อหาย้อนหลัง Workbook ระยะ 3 ที่แก้ไขและบันทึกใหม่ก่อนนำเข้าระยะ 4 อาจขาดหลักฐานที่จะเชื่อม ID จาก bytes เดิม ผู้ใช้ตรวจ preview ก่อนยืนยัน

## การเลือกฐานเมื่อไฟล์เปลี่ยน

| เหตุการณ์ | ผล |
|---|---|
| Save As | ตรวจที่ FileSaved ถ้าปลายทางยังไม่มีฐาน ผู้ใช้เลือก clone หรือสร้างฐานใหม่ได้ การยกเลิกจะปิดการเชื่อมต่อ pane ในรอบนั้น ถ้ามีฐานแล้ว เปิดได้เฉพาะเมื่อ ownership ตรง |
| เปิดไฟล์สำเนาหรือชื่อเดียวกันอีก share | path hash เป็นคนละค่า เปิดฐานของแต่ละโมเดลแยกกัน โดยเฉพาะใน custom shared root |
| Rename หรือย้ายโมเดลเดิม | ใน Sync Hub เลือก Move to renamed model จากฐานต้นทาง เลือกโมเดลที่ตำแหน่งใหม่และปลายทางว่าง ModelId และ DatabaseId คงเดิม บันทึก Rebind ใน IdentityHistory ต้นทางเก็บหลักฐานการย้ายและหยุดรับ write หากย้ายโมเดลไปแล้ว ใช้ Reconnect a moved model ระบุ path เดิม เลือก storage ปลายทางว่างใน Sync Hub และยืนยันการสลับฐาน |
| ย้าย storage ของโมเดลเดิม | Move สร้าง snapshot ตรวจฐานและ attachments ถือ lock ทั้งสองฝั่ง publish attachments ก่อนฐาน ตรวจหลักฐานการย้ายเมื่อเริ่มเขียนที่ต้นทางรอบต่อไป |
| Clone | สร้าง GUID เจ้าของใหม่ทั้งคู่ คง issue GUID กับลูกของ issue เพื่อใช้ภายในสำเนา ตัดลิงก์ document เดิมและล้าง clash snapshots บันทึก lineage ต้นทางยังเขียนได้ |
| Merge | ใช้ sync preview ราย issue GUID ที่ข้อมูลต่างกันต้องเลือกวิธีจัดการ Cross-model merge สร้างรายการแบบ Manual ตัด source/viewpoint ของโมเดลเดิม และปฏิเสธ tombstone ต่าง origin |

## การทดสอบกับ Navisworks และ SMB

ใช้สำเนาโมเดลสำหรับ QA และ share ทดสอบที่ทิ้งได้ สังเกตทั้ง model/database ID ใน SQLite, issue GUID, จำนวนแถว, ไฟล์แนบ และ journal หลังเปิดใหม่

1. เปิด NWF สองไฟล์ชื่อเดียวกันคนละ share จากสองเครื่อง ตรวจว่า pane และ context menu เลือกคนละฐาน เปิดไฟล์เดียวกันผ่าน mapped drive และ UNC ตรวจว่าได้ owner และ writer เดียวกัน
2. Save As จากหน้าจอที่เปิด pane อยู่ ทดสอบทั้ง clone, ฐานใหม่ และ cancel เปิดทั้งสองสำเนาพร้อมกัน ตรวจว่าบันทึกที่ไฟล์หนึ่งไม่เปลี่ยนอีกไฟล์ และทดสอบ rename/rebind ก่อนเปิดฐานปลายทาง
3. Import Clash ตัวเดียวจาก context และ batch ทดสอบ group, result, duplicate test และ rerun สลับ document ระหว่าง dialog ตรวจสถานะ Resolved/Approved และ history
4. สร้าง viewpoint ของผู้ใช้และของ issue ทดสอบ replace/delete, Save As, บันทึก document และเปิดใหม่ ตรวจทั้ง Saved Viewpoints และตาราง OwnedViewpoints
5. นำ BCF เดิมเข้าอีกครั้งแล้วเปลี่ยน snapshot ภายใต้ topic GUID เดิม ตรวจ conflict นำ sync ข้ามโมเดลชื่อเดียวกัน ตรวจคำยืนยัน การตัด link และการป้องกัน deletion
6. Restore backup ถูกโมเดลและผิดโมเดล หยุด network ขณะ move/clone ก่อนและหลัง publish แล้วเชื่อมใหม่จากอีกเครื่อง ตรวจว่ามีปลายทางสมบูรณ์ชุดเดียว การย้ายปิด write ต้นทาง และ clone ใช้ owner ใหม่
7. ทดสอบ journal ค้างจาก session ก่อนหน้า จากฐานอื่น และจากรุ่นก่อน v18 ตรวจว่า reader ไม่ cleanup และ writer ไม่ replay ข้าม scope
8. ทดสอบ DFS, DNS aliases, junction/short path, การตัด SMB session และการ remap drive กับโครงสร้างเครือข่ายที่จะใช้งานจริง Windows อาจให้ UNC คนละชื่อสำหรับ share ทางกายภาพเดียวกัน

## ขอบเขตของหลักฐานและการทดสอบอัตโนมัติ

- การเปรียบเทียบ path ใช้ canonical hash สำหรับ ownership กรณี LocalAppData และ custom root มีการค้นหา hash ด้วยสูตรเดิมเฉพาะเพื่อหาไฟล์ที่ v17 เคยสร้างไว้ ถ้าพบทั้งตำแหน่งเดิมและใหม่ระบบหยุดให้ตรวจสอบ ฐานเก่าที่มีเพียง drive letter ซึ่งไม่มี mapping เดิมให้เทียบต้องใช้ข้อมูลจากเครื่องที่ทราบ mapping
- การป้องกัน storage ซ้อนกันตรวจชื่อ canonical, reparse points และเปรียบเทียบ volume/file ID ของ directory กับ ancestor ที่มีอยู่ทั้งสองทิศทาง เมื่อ filesystem ให้หลักฐานไม่เพียงพอจะหยุดการย้าย
- การย้ายหรือ rebind ต้องเข้าถึง storage ต้นทางได้และมีปลายทางว่าง เมื่อเปิดโมเดลใหม่ไปแล้วจนมีฐานใหม่ที่ปลายทาง ให้เลือกราก storage ว่างสำหรับ reconnect ระบบจะเก็บฐานปลายทางเดิมไว้ การ retry clone ที่ปลายทางเดิมตรวจ owner และ lineage ก่อนคืนผล
- หากแทนที่เนื้อหา NWF/NWD ด้วยไฟล์อื่นที่ path เดิมโดยเก็บฐานเดิมไว้ การตรวจ path และ SQLite metadata เพียงอย่างเดียวไม่สามารถตรวจพบได้ การยืนยันว่าเป็นโมเดลเดิมในการ rebind จึงยังเป็นการตัดสินใจของผู้ใช้
- Sync ที่ค้างหลังเริ่ม commit เก็บไฟล์ preview พร้อม receipt สำหรับชุดรายการนั้น เมื่อ retry จบ ชุดไฟล์ชั่วคราวใน temp ของเครื่องเดียวกันที่มี database และ receipt ตรงกันจึง cleanup ได้ ไฟล์จากเครื่องอื่นหรือการเลือกชุดรายการต่างกันอาจยังเหลือไว้สำหรับตรวจสอบ
- Backup checksum และ package digest ตรวจการเปลี่ยนแปลงและความไม่สอดคล้องของไฟล์ การพิสูจน์ว่าใครเป็นผู้สร้าง package ต้องใช้หลักฐานนอก archive
- Regression suite ใช้ SQLite จริงใน temporary directory, SQL fixtures v1–v18, normalized path และ document key โดยไม่ต้องมี live document มีการหยุด child process ที่จุด publish ของ media และ storage รวมถึงจำลอง writer fence ล้มเหลว ผลทดสอบเหล่านี้แยกจากพฤติกรรม event ของ Navisworks และ semantics ของ SMB/DFS ที่ต้องทดสอบหน้างาน

## ไฟล์ที่เกี่ยวข้อง

| ส่วน | ไฟล์ระยะ 4 |
|---|---|
| Domain | ContentIdentity.cs, ImportIdentity.cs, SourceIdentity.cs, Issue.cs, IssueComment.cs, SyncModels.cs |
| ฐานและ recovery | DatabaseOwner.cs, DatabaseStorageResolver.cs, IssueDatabase.cs, IssueDatabaseMigrator.cs, MediaJournal.cs, StorageRecovery.cs, DocumentRecovery.cs |
| การรับส่งข้อมูล | IssueBackupService.cs, IssueSyncService.cs, BcfService.cs, BcfImportRow.cs, IssueExcelService.cs, IssueImageService.cs, IssueAttachmentService.cs |
| Navisworks และ UI | BIMIssueManagerClashActionPlugin.cs, ClashIntegrationService.cs, ClashImportRecovery.cs, IssueManagerControl.cs, BatchClashImportForm.cs, BatchViewpointImportForm.cs, ClashSyncForm.cs, SyncHubForm.cs, SyncMergePreviewForm.cs, StringsEn.cs, StringsTh.cs |
| Fixtures และ tests | Fixtures/18-ownership.sql, IdentityTests.cs, Program.cs, RecoveryTests.cs, SharedStorageTests.cs |


