# การกู้คืน operation ของ BIM Issue Manager

ใช้กับ SQLite schema v17 และ Navisworks Manage 2027 คำว่า commit ด้านล่างหมายถึงหลักฐานที่ writer คนถัดไปใช้ตัดสินผลได้ การเรียก Navisworks API สำเร็จมีผลใน document ที่เปิดอยู่ ส่วนการบันทึก NWF ลงดิสก์ขึ้นอยู่กับผู้ใช้

## Inventory และขอบเขตความเสียหาย

| Operation | ส่วนที่เปลี่ยนและช่วงเสี่ยง | หลักฐาน commit | เมื่อพลาดหรือรันซ้ำ |
|---|---|---|---|
| เพิ่ม snapshot หรือ attachment | สร้าง intent ก่อนเขียนไฟล์ staging, flush, rename ไปปลายทาง แล้วเพิ่ม row | SQLite row ที่มี issue ID, media ID และ relative path ตรงกัน | ถ้ายังไม่มี row ให้ทิ้งไฟล์ของ operation ถ้ามี row ต้องพบไฟล์ก่อนลบ journal การนำเข้าที่ใช้ ID เดิมข้ามรายการที่ลงทะเบียนแล้ว |
| แก้ภาพและ Paint | เขียนภาพใหม่เข้า stage แล้วสลับด้วย File.Replace ระหว่างสลับกับเขียน history อาจเห็นภาพใหม่ก่อน SQLite commit | history ID ของการแก้ครั้งนั้น | ถ้าขาด receipt ให้คืนภาพเดิมจาก .stage.old ถ้ามี receipt ให้เก็บภาพใหม่ Paint ใช้ ID เดิมเมื่อ retry การบันทึกครั้งเดียวกัน |
| ลบภาพหรือไฟล์แนบ | ย้ายไฟล์จริงไป staging ก่อนแก้ rows | transaction ลบ media และอัปเดตข้อมูลที่เกี่ยวข้อง | rollback คืนไฟล์ให้ row เดิม commit แล้วจึงล้าง staging ถ้าพบข้อมูลขัดกันให้เก็บ journal |
| ลบ issue เดี่ยวหรือเป็นกลุ่ม รวมถึง sync tombstones | บันทึก GUID ของ viewpoint ที่เกี่ยวข้อง ย้าย media ของทุก issue แล้วลบ issues และข้อมูลลูกตาม transaction เดิม รวม comments, history, custom values, watchers และ tombstones | SQLite transaction เดียวของทั้งกลุ่ม | เลือกทั้งกลุ่มสำเร็จหรือ rollback ทั้งกลุ่ม ส่วน Saved Viewpoint อาจรอเปิดโมเดลที่ถูกต้อง ลบได้เมื่อ issue หายจริงและไม่มี issue อื่นอ้าง GUID นั้น เก็บ delete intent ไว้จนตรวจการบันทึกโมเดลได้ |
| Sync import | อ่าน manifest และตรวจสื่อที่เลือกก่อน mutation แล้วบันทึก custom-field definitions, issue metadata, comments และ media แยกขั้น การหยุดกลาง package อาจเหลือรายการที่ commit แล้ว | metadata ใช้ history receipt จาก package ID และ issue ID ส่วนลูกใช้ ID เดิม รายการที่เลือกและ decision มี receipt เมื่อเสร็จ | เปิด preview จาก package เดิมเพื่อเทียบข้อมูลจริง ข้าม metadata ที่มี receipt และเติมเฉพาะลูกที่ขาด การลบตาม tombstones ใช้ batch delete |
| Excel import | อ่าน workbook ก่อนเขียน แล้วใช้ transaction เดียวกับชุดแถวที่เลือก | issue ID ของแถวมาจากเนื้อหา workbook กับ row number และยังตรวจ source reference เดิม | นำเข้าไฟล์เดิมซ้ำข้าม ID ที่มีอยู่หรือมี tombstone การแก้และบันทึก workbook ใหม่อาจทำให้ hash เปลี่ยน |
| BCF import | preview อ่าน topic, camera และ snapshot ก่อนสร้าง issue หลังจากนั้นเติม comment, snapshot และ viewpoint ทีละขั้น | topic GUID ให้ issue ID คงที่ แต่ละ comment และ snapshot มี key และ topic มี completion receipt | topic ที่เริ่มด้วยเวอร์ชันนี้และยังไม่เสร็จเปิดให้นำเข้าซ้ำโดยรักษา metadata เดิม topic เดิมจากเวอร์ชันก่อนยังคงกติกา duplicate เดิม |
| Context และ batch clash import | บันทึก intent ใน creation history พร้อมค่า status และ assignee เดิม แล้ว push clash, เก็บภาพ และเชื่อมมุมมอง การจับภาพเสริมใน context อาศัยภาพใน dialog ของรอบนั้น | source reference ป้องกัน issue ซ้ำ แต่ละภาพมี ID คงที่ มี receipt หลัง push และหลังจบทั้งรายการ | retry อ่าน issue ที่มีอยู่ รายการค้างใน batch เลือกซ้ำได้ สถานะ Resolved/Approved ใช้กติกาเดิม ถ้าค่า clash ถูกเปลี่ยนจากภายนอกให้ตรวจด้วย Clash Sync ถ้าภาพเสริมยังอยู่ในหน่วยความจำตอน process ปิด ต้องจับภาพที่ขาดอีกครั้ง |
| สร้างหรือแทนที่ Saved Viewpoint รวม editor, clash, BCF และการคัดลอก viewpoint | จด old GUID และ model hash ก่อนแก้ document ตั้งชื่อชั่วคราวที่มี operation ID ก่อนเพิ่มหรือแทนที่ จด GUID ที่ Navisworks คืนก่อนเขียน SQLite | SQLite เก็บ GUID ของลิงก์ ตัว Saved Viewpoint อยู่ใน document | UI ตรวจ model hash, issue และผู้ถือ GUID ก่อนเชื่อมรายการค้าง ใช้ token หรือ GUID ตามขั้นที่ทำสำเร็จ ถ้าหลักฐานขัดกันให้คงไฟล์ไว้ การเชื่อมสำเร็จแล้วต้อง Save โมเดลเพื่อเก็บมุมมองหลังปิด |
| นำเข้าจาก Saved Viewpoints แบบกลุ่ม | สร้าง issue ตาม source reference, สร้างสำเนา viewpoint และเก็บ snapshot ที่เลือก การจับภาพย้าย active view ชั่วคราว | issue, link และภาพ commit แยกกัน | รายงานขั้นที่ล้มเหลวและคืน view เมื่อ document เดิมยังเปิดอยู่ สำเนาใช้ document journal ส่วนการเติมภาพภายหลังทำผ่าน issue |
| Backup และ restore | backup ทำ snapshot และสร้าง archive ชั่วคราวก่อน publish ส่วน restore แตกไฟล์ใน storage เดียวกัน migrate และตรวจ reference ก่อนสร้าง safety backup แล้วสลับ DB กับ attachments | restore commit เมื่อยืนยัน schema, integrity และไฟล์ที่ติดตั้ง แล้วเผยแพร่ marker validated | ก่อน marker ให้คืนชุดเก่า หลัง marker ให้ตรวจปลายทางแล้วล้าง staging เท่านั้น มีขั้นกู้การย้าย DB ก่อน SQLite initialization เพื่อรองรับช่วงที่ canonical DB หายไป |
| CopyDatabaseTo และการเปลี่ยน storage | ใช้ writer ที่ต้นทางและล็อกปลายทาง ทำ SQLite backup กับสำเนา attachments ตรวจ reference แล้ว publish attachments ก่อน database | rename staged database ไปปลายทางเป็นขั้นสุดท้ายที่เผยแพร่ชุดใหม่ | ถ้าหยุดก่อน rename ให้คืน attachments เข้า stage แล้ว retry ถ้าหยุดหลัง rename ให้ใช้ชุดปลายทางที่ครบ การเปลี่ยน settings เป็นขั้นถัดไป ต้นทางยังอยู่ |
| Export Excel, BCF, sync และ backup | เขียน archive ชั่วคราวข้าง output ก่อน replace หรือ rename | ชื่อปลายทางชี้ archive ที่เขียนเสร็จแล้ว สำหรับ sync การบันทึก export log เป็น SQLite commit แยก | เมื่อ process หยุดก่อน publish ไฟล์เดิมยังอยู่ อาจพบไฟล์ .tmp หลัง crash ถ้า sync หยุดหลัง publish แต่ก่อนลง log ให้ตรวจ archive กับประวัติแยกกัน |

## หลักฐานและการเปิดใหม่

- Writer ใช้ lock ของระยะ 2 และกั้น recovery กับ mutation ใน process เดียวกัน LocalAppData ใช้ handle ของไฟล์ `issues.db.operation` ตลอด operation ชั้นนอก ไฟล์นี้อาจอยู่หลังปิดแอปได้ การมีไฟล์อย่างเดียวไม่แปลว่ามีผู้ถือ lock
- `.bim-recovery/<GUID>.xml` เก็บชนิด operation, session, UTC, phase และ relative paths ของ media ไฟล์ `.stage` กับ `.stage.old` เป็นส่วนของ operation เดียวกัน จำกัดไม่เกิน 256 manifests, 1 MiB ต่อ manifest และ 4,096 paths ต่อ operation ตรวจ GUID, รูปแบบ path และ reparse point ก่อนทำ recovery ตัวอ่าน marker จากระยะ 2 ยังรองรับข้อมูลเก่า
- `.bim-document/<issue GUID>.xml` ระบุ document, operation, phase และ GUID ก่อน/หลัง Writer ทำส่วน Navisworks บน UI thread เมื่อ document ตรงกัน Reader อ่านสถานะค้างได้ การ restore หรือย้าย storage ต้องรอให้ document journal ถึงปลายทางก่อน
- `.bimissue-restore-<GUID>` และ `.copy-<GUID>` เก็บ operation.xml, swap.intent และ staging การ restore มี validated หลังตรวจปลายทาง ชื่อที่ต่อท้าย .finished หมายถึง cleanup ของ operation ที่ถึงปลายทางแล้ว ส่วน pre-restore-*.bimbackup เป็น safety backup สำหรับคืนข้อมูลก่อน restore
- เมื่อมีข้อความ pending ให้เก็บ directory ตามที่แสดงไว้พร้อมฐานข้อมูลและ attachments เปิดด้วย writer หลัง storage กลับมา ถ้าเป็น viewpoint ให้เปิดโมเดลเดิม การลบ journal โดยลำพังจะทำให้สูญเสียหลักฐานตัดสินใจ
- ไฟล์ preview ที่แตกจาก sync package และไฟล์ Paint อยู่ใน temp ของ Windows และอาจค้างเมื่อ process ถูก kill การ retry sync ใช้ต้นฉบับ .bimsync จึงไม่ต้องอาศัย temp เก่าที่ไม่สมบูรณ์ งานที่มีเพียงข้อมูลในหน่วยความจำก่อนกดบันทึกอาจต้องทำใหม่

## ไฟล์ที่เปลี่ยน

| ส่วน | ไฟล์ |
|---|---|
| SQLite และ storage | `Infrastructure/SQLite/IssueDatabase.cs`, `MediaJournal.cs`, `StorageRecovery.cs`, `ManagedMediaFiles.cs` |
| ไฟล์ที่จัดการและ backup | `Infrastructure/Images/IssueImageService.cs`, `Infrastructure/Attachments/IssueAttachmentService.cs`, `Infrastructure/Backup/IssueBackupService.cs` |
| Import และ export | `Domain/ImportIdentity.cs`, `Infrastructure/Sync/IssueSyncService.cs`, `Infrastructure/Excel/IssueExcelService.cs`, `Infrastructure/Bcf/BcfService.cs` |
| การเชื่อม Navisworks | `BIMIssueManagerClashActionPlugin.cs`, `Infrastructure/Clash/ClashIntegrationService.cs`, `ClashImportRecovery.cs`, `Infrastructure/Viewpoints/DocumentRecovery.cs`, `ViewpointLibrary.cs`, `ViewpointIntegrationService.cs` |
| หน้าจอ | `Presentation/IssueManagerControl.cs`, `IssueImagesForm.cs`, `BatchClashImportForm.cs`, `BatchViewpointImportForm.cs` |
| Regression และเอกสาร | `tests/BIMIssueManager.RegressionTests/Program.cs`, `RecoveryTests.cs`, `docs/phase-3-operation-recovery.md` |

## ตรวจรับบน Navisworks และ shared storage

ใช้สำเนา NWF, ฐานข้อมูล, โฟลเดอร์เครือข่ายและชุดนำเข้าสำหรับทดสอบโดยเฉพาะ ตรวจ issue ID, GUID, history, เนื้อไฟล์และ journal ก่อนและหลังเปิดใหม่สองครั้ง

1. นำเข้า context และ batch clash ทั้ง New, Active, Resolved และ Approved ทดสอบ edit assignee ระหว่าง retry และสลับเอกสารระหว่าง batch ตรวจว่า issue เดิมอยู่ครบและรายการที่ค้างมีรายละเอียดตรงกับ clash นั้น
2. สร้าง แทนที่ เปลี่ยนชื่อ และลบ Saved Viewpoint ทั้งในโฟลเดอร์และที่ root ทดสอบสอง issue ที่อ้าง GUID เดียว เปิดผิดโมเดลก่อนเปิดโมเดลเดิม และปิด Navisworks ทั้งแบบบันทึกกับไม่บันทึก NWF
3. จับ snapshot ใหม่ แก้ภาพด้วย editor และ Paint ทำให้ไฟล์ถูกล็อกตอน publish หรือ cleanup แล้วเปิดซ้ำ ตรวจ pixel, history, ภาพก่อนแก้ และตำแหน่งไฟล์ชั่วคราวที่รายงาน
4. นำเข้า Excel, BCF และ sync ซ้ำหลังหยุดตรงกลาง เปลี่ยน metadata ของ issue ที่ commit แล้วก่อน retry ตรวจ counts, comments, media และลิงก์จริงใน document
5. ปิด process ระหว่างเขียน journal, stage, rename, SQLite commit และ cleanup จากนั้นให้ writer อีกเครื่องเปิด ใช้ SMB จริงทดสอบ disconnect/reconnect ในทุกช่วง โดยให้ reader เปิดค้างและตรวจว่าไม่มีไฟล์เปลี่ยนจาก reader
6. Restore v8/v10/v16/v17 เมื่อมี media journal และเมื่อมี document journal ทดสอบ copy ไป storage ใหม่โดยตัดการเชื่อมต่อระหว่าง publish attachments กับ publish DB ตรวจทั้งปลายทาง ต้นทาง และ safety backup ก่อนสลับ settings
