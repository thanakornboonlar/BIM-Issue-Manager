# ระยะ 5 — Technical debt และ regression safety net

เริ่มจาก commit `2c3a7e6` บน worktree สะอาด ชุดเดิมผ่าน 105 กรณี ข้อมูลทดสอบเป็น fixtures สังเคราะห์ ใช้ SQLite จริงสำหรับการตรวจ transaction และใช้ process ลูกสำหรับการทดสอบที่ต้องหยุด writer โดยไม่เรียก Dispose

## Technical debt และสิ่งที่เปลี่ยน

| ลำดับความเสี่ยง | ก่อนแก้ | หลังแก้และ contract ที่ทดสอบ |
|---|---|---|
| สูง • recovery ผิดฐาน | ตัวอ่าน media, document และ temporary XML เปรียบเทียบ owner สอง field ซ้ำกัน | DatabaseOwner.MatchesJournalScope เปรียบเทียบ database GUID รูป D และ storage hash แบบตรงตัว ตัวอ่านแต่ละชนิดยังตรวจ kind, model, operation, phase และขนาดตามรูปแบบของตน StorageRecovery ตรวจ staged SQLite เพิ่มตาม protocol ของ storage |
| สูง • conflict และสิทธิ์เขียน | BCF และ Sync เขียน INSERT OR IGNORE และอ่าน digest คนละชุด | VerifyDigest รับชื่อตารางจากสอง caller ภายในและใช้ SQL ร่วมกัน การ preview เปิด read connection การ register เปิด write connection เสมอ ทั้งสอง namespace ใช้ GUID เดียวกันได้ การเปลี่ยน digest ต้องเกิด conflict และข้อมูลเดิมต้องยังอ่านได้ |
| สูง • import ซ้ำ | lookup ของ AddFromSource, bulk import และ preview คำนวณ source key และ query แยกกัน | ใช้ ContainsSourceReference ร่วมกับ SourceIdentity.Normalize โดยส่ง connection และ transaction เดิมสำหรับการเขียน Source type ยังเป็นส่วนหนึ่งของ key |
| สูง • migration และ restore ที่หยุดกลางทาง | มี test เปิด fixture ทุก version แต่มีตัวอย่าง rollback เฉพาะบาง transition การหยุด restore ยังข้ามช่วงย้าย attachments | เพิ่ม trigger ในฐานทดสอบให้ version stamp แต่ละ v1→v2 ถึง v17→v18 ล้มเหลว ตรวจ exception เฉพาะและเปรียบเทียบ bytes ทั้งฐาน เพิ่ม crash หลัง intent หลังย้าย attachments เดิม และหลัง publish attachments ใหม่ |
| สูง • writer และ nested operation | BeginWrite ถือ monitor กับ local operation handle ส่วน OpenWriteConnection คืน handle ผ่าน connection disposal การเอา lock ชั้นใดออกอาจเปิดทางให้ writer ที่สอง | เพิ่ม test ให้ session ที่สองพยายามเขียนหลัง scope ชั้นในจบ และสำเร็จหลังชั้นนอกจบ การรวม lock scope เพิ่มเติมต้องมีหลักฐานเรื่อง recovery ที่ทำงานก่อนเพิ่ม write depth |
| กลาง • flakiness และ fault injection | worker เขียนผลแข่งกับ parent ที่อ่านและ sleep ค้าง writer หลายจุด reset hook เป็น null เอง | worker publish ผลด้วย rename, ถือ writer จน parent ส่งสัญญาณหรือ kill ใช้เวลาเป็น timeout เท่านั้น Checkpoints คืน delegate ก่อนหน้าแม้เกิด exception หรือซ้อน scope ใช้ StartWorker และ StopWorker ร่วมกัน |
| กลาง • cost ในการทดสอบ | pure tests เปิด SQLite และผู้พัฒนาต้องรัน process crash/heartbeat ไปด้วย | เลือก suite ก่อนสร้าง fixture แยก TestFixtures สำหรับ schema, ZIP, media, journal, assertions และ temp root ออกจาก runner |
| ต่ำ • โค้ดและเอกสารเก่า | มี private GetDatabasePath ที่ไม่มี caller และ README แสดงผลของระยะ 1 | ลบ helper และติดป้ายผลเดิมเป็น historical พร้อมวิธีรัน suite ปัจจุบัน |

## วิธีรัน

ใช้ Windows x64, .NET Framework 4.8, SQLite dependency ของโครงการ และ DLL ของ Navisworks Manage 2027 เปิด PowerShell จาก root ของ repo แล้วรัน

```powershell
dotnet build tests/BIMIssueManager.RegressionTests -c Release
if ($LASTEXITCODE -ne 0) { throw "Release build failed" }
$env:PATH = 'C:\Program Files\Autodesk\Navisworks Manage 2027;' + $env:PATH
$runner = '.\tests\BIMIssueManager.RegressionTests\bin\Release\net48\BIMIssueManager.RegressionTests.exe'
& $runner
```

ถ้า restore dependencies ไว้แล้ว ใช้ `--no-restore` ตอน build ได้ รอให้ runner จบก่อน rebuild ลง directory เดิมบน Windows เนื่องจาก process ถือ DLL อยู่

| คำสั่ง | เหมาะกับการตรวจ |
|---|---|
| `& $runner --suite pure` | Status mapping, canonicalization ด้วย mapping จำลอง, deterministic vectors และ hook scopes ไม่มี SQLite fixture |
| `& $runner --suite sqlite` | SQL fixtures, migration และ rollback, source, tombstone และ receipt ผ่านฐานใหม่ต่อกรณี |
| `& $runner --suite files` | Backup, packages, storage move/clone/rebind, journal, reader และ I/O failure ภายใน process |
| `& $runner --suite process` | Process crash, แย่ง writer และ idle heartbeat มีทั้ง timeout ราย worker และ timeout 75 วินาทีต่อกรณี |
| `& $runner` | ทุกกลุ่มใน process หลักเดียว ตรวจการรั่วข้าม test และคืน exit code ที่ระบบ build ใช้ได้ |

Runner และ child process เริ่ม Loc ด้วย AppSettings ในหน่วยความจำ กรณีทดสอบกำหนด storage mode เองเพื่อแยกการตั้งค่าทดสอบออกจากโปรไฟล์ผู้ใช้

## Regression matrix

| Boundary | กรณีและหลักฐานที่ต้องตรวจ |
|---|---|
| Schema v1–v18 | initialize, เปิดซ้ำ, SQLite integrity, fault ตอน stamp แต่ละ transition และ rollback ทั้งฐาน |
| Backup/restore | restore fixtures v8, v10, v16, v17 และ round-trip backup v18 ตรวจ history, sequence, media, safety backup, wrong owner, checksum, missing rows/files และ recovery ซ้ำสองรอบทั้งก่อนและหลัง validated marker |
| Storage | wrong model, same model ที่ copy SQLite ไปผิด storage, same-name model, LocalAppData, read-only, lock loss, alias ผ่าน junction, overlap สองทิศทาง, move/clone/rebind และ process kill หลังย้าย attachments ก่อน publish DB ตรวจ lineage และชุดไฟล์ปลายทาง |
| Reader | ตรวจเส้นทางเขียนผ่าน Add, restore, backup, move, clone, rebind, receipt registration, migration/adoption และ journal cleanup ตรวจผลจากฐาน ไฟล์ หรือ lock หลังถูกปฏิเสธ |
| Issue และลูกของ issue | GUID ซ้ำกับ payload ต่างใน issue/comment/image/attachment ป้องกัน tombstone replay และการใช้ typed source เดิมซ้ำ ตรวจ GUID, เนื้อหา และจำนวน row หลัง retry |
| Excel | phase-3 workbook hash/row receipt, workbook copy หรือ export ใหม่และ reorder, scoped workbook ที่ส่งออกจากฐานเดิมหรือจากฐานอื่น ตรวจ GUID และ document link |
| BCF และ Sync | topic GUID ซ้ำใน ZIP, topic digest conflict, package ID เดิมต่าง bytes, issue conflict, foreign tombstone, media crash/retry และ receipt ที่บันทึกจริง |
| Clash และ Saved Viewpoint | legacy source alias, result/group, status คู่ต่าง ๆ และ document-key guard เมื่อ Save As ส่วน navigation, replace/delete และลำดับ event บน UI ต้องตรวจใน host |

## ผลที่ตรวจได้บนเครื่องพัฒนา

Release build ของ regression project และ add-in ที่อ้างอิงผ่านด้วย 0 errors มีคำเตือน NU1900 ขณะ NuGet พยายามอ่านข้อมูล vulnerability จาก feed ที่เข้าไม่ถึง ชุดเต็มผ่าน 138 กรณี เพิ่มจาก baseline 33 กรณี ผลจากการเลือก suite แยกคือ Pure 5, SQLite 47, Files 61 และ Process 25

ไฟล์ production ที่เปลี่ยนได้แก่ IssueDatabase.cs, DatabaseOwner.cs, MediaJournal.cs, DocumentRecovery.cs, IssueBackupService.cs และ Loc.cs ฝั่ง tests เปลี่ยน Program.cs, IdentityTests.cs, RecoveryTests.cs และ SharedStorageTests.cs เพิ่ม BoundaryTests.cs, TestFixtures.cs และ TestWorkers.cs ส่วนวิธีใช้ปรับใน tests/README.md กับเอกสารฉบับนี้

## งานคงเหลือและข้อจำกัด

- UI handlers ใน IssueManagerControl และ SyncHubForm ประสาน preview, การยืนยัน, commit และ refresh การรวม handler ทั้งก้อนเสี่ยงเปลี่ยนลำดับ event ควรเก็บผล manual test ของทั้งสองจุดก่อนย้าย orchestration
- ตัวอ่าน journal ยังมี validation เฉพาะ format การอ่าน temporary record ใช้ข้อจำกัด XML คนละชุดกับ record ที่อนุญาตให้ replay และ storage recovery อาจเกิดก่อนเปิด SQLite จึงต้องตรวจคนละระดับ
- ข้อยกเว้นจาก rollback หรือ publish บางเส้นทางบอกได้เฉพาะขั้นที่ยืนยันแล้ว ให้เก็บ inner exception, marker และ safety backup เมื่อตรวจปัญหา การจำลอง crash บน local disk ยังยืนยัน durability หลังไฟดับบน NAS ไม่ได้
- Full suite ยังใช้เวลารอ heartbeat จริง การแยก process suite ช่วยให้รันเฉพาะ SQL หรือ pure contracts ได้เร็วขึ้น การวัด wall-clock บนเครื่อง CI ที่ใช้งานร่วมกันอาจต่างกัน
- Fixture เก่าไม่มี checksum หรือ owner GUID ที่สร้างในรุ่นหลัง การทดสอบ migration ยืนยันการตีความหลักฐานที่มีอยู่ ส่วนไฟล์โมเดลคนละไฟล์ที่มาแทนกัน ณ path เดิมยังต้องตรวจใน workflow ของผู้ใช้

## ตรวจรับใน Navisworks และ SMB

ใช้โมเดล QA สองสำเนา ฐานและ share ที่สร้างสำหรับทดสอบโดยเฉพาะ

1. Save As ในขณะที่ pane และ preview เปิดอยู่ เลือก clone, fresh และ cancel เปิดต้นทางกับสำเนาพร้อมกัน ตรวจ owner และจำนวน issue หลังเขียนแต่ละฝั่ง
2. ทดสอบ context และ batch clash ทั้ง result/group รวม Resolved/Approved สลับเอกสารก่อนยืนยัน ตรวจ status ใน Clash Detective และ source GUID ใน SQLite
3. ทดสอบ user-owned และ issue-owned Saved Viewpoint ระหว่าง save, replace, delete และ reopen ตรวจสิ่งที่เหลือทั้งใน document และ journal
4. Import BCF และ Sync ผ่านทั้งสอง UI เมื่อชื่อไฟล์ตรงแต่ owner ต่าง ลอง restore backup ผิดโมเดล ตรวจข้อความ conflict และ refresh หลัง failure
5. สองเครื่องเปิด SMB ผ่าน mapped drive และ UNC ตัด network ก่อนและหลัง publish ของ move/clone/rebind ตรวจ writer, database ID และ attachments หลัง reconnect ทดสอบ session เก่า, DFS aliases และ permission จริงของ share

## เมื่อเพิ่ม feature

กำหนด owner ของข้อมูลและจุด commit ก่อนเขียน implementation เพิ่ม characterization test ที่ service entry point ระบุผลหลัง retry และหลัง failure เลือก suite ตาม dependency ที่ต้องใช้ หาก feature เขียนทั้ง SQLite กับไฟล์ให้ใช้ operation guard และ recovery protocol ที่มีอยู่ พร้อม assert ทั้ง row และ bytes หลัง reopen หากแตะ Navisworks ให้ตรวจ document key ก่อน mutation และเพิ่มขั้นตรวจใน host ที่ระบุสิ่งที่จะสังเกตได้
