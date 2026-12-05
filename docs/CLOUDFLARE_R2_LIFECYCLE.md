# Cloudflare R2 lifecycle สำหรับ BIM Issue Manager

## Prefix และการเก็บรักษา

| Prefix | ข้อมูล | การเก็บรักษา |
| --- | --- | --- |
| `bimsync-staging/` | ไฟล์จาก URL อัปโหลดที่ยังรอตรวจและ commit | ตั้งกฎหมดอายุเมื่อมีอายุ 1 วัน |
| `bimsync-packages/` | แพ็กเกจ Cloud Sync ที่ Desktop และ Web ใช้ดึงการเปลี่ยนแปลง | ลบผ่าน Compaction หลังมี snapshot และสื่อครบ |
| `media/` | รูปและไฟล์แนบที่จัดเก็บตาม SHA-256 ระดับโปรเจกต์ รวมถึง cache รุ่นเดิม | เก็บตลอดอายุโปรเจกต์ |
| `models/` | ไฟล์โมเดล 3D | เก็บตามอายุโมเดล |
| `clash-reports/` | ไฟล์รายงาน Clash | เก็บตามอายุรายงาน |

Client ที่รองรับ staging จะขอ URL สำหรับเขียนที่ `bimsync-staging/` ระบบตรวจแพ็กเกจและบันทึกฉบับที่ผ่านการตรวจไปยัง `bimsync-packages/` จากนั้นจะพยายามลบไฟล์ staging เมื่อ commit สำเร็จ หรือเมื่อแพ็กเกจถูกปฏิเสธด้วย 400/403 หลังยืนยันใบรับอัปโหลดแล้ว Client รุ่นเดิมยังเขียนไปยัง prefix เดิมได้ กฎนี้เริ่มครอบคลุมการอัปโหลดเมื่อ client ส่งคำขอ staging.

## ตั้งกฎหมดอายุ

1. เปิด **Cloudflare Dashboard → R2 → bucket ของ BIM Issue Manager → Settings → Object Lifecycle Rules**.
2. เพิ่มกฎชื่อ `expire-bimsync-staging` ใช้ prefix `bimsync-staging/` ระบุ **Delete objects after 1 day** แล้วเปิดใช้งาน.
3. ตรวจสอบ prefix และ action ก่อนบันทึก กฎแบบ prefix ว่างครอบคลุมทั้ง bucket.
4. ทดลองใน bucket ทดสอบโดยใช้แพ็กเกจที่ละทิ้งหนึ่งไฟล์และแพ็กเกจที่ commit แล้วหนึ่งไฟล์ ตรวจว่าไฟล์แรกมีเวลาหมดอายุและไฟล์ที่สองยังดึงจาก Desktop ได้.

ค่า 1 วันคืออายุที่เข้าเกณฑ์หมดอายุ เวลาลบจริงขึ้นกับการประมวลผลของ R2 และโดยทั่วไปเกิดภายใน 24 ชั่วโมงหลังเวลาหมดอายุ. [Cloudflare R2 Object lifecycles](https://developers.cloudflare.com/r2/buckets/object-lifecycles/)

## Compaction ของแพ็กเกจที่ commit แล้ว

Project Admin ใช้ `POST /api/cloud-sync/compact` กับ `projectId` และ `buildingId` ค่าเริ่มต้นคือ `dryRun: true`, `retentionDays: 30` และ `minKeepPackages: 5`. ตรวจรายการ `candidates` จาก dry run ก่อนส่ง `dryRun: false`. บริการจะตรวจไฟล์ที่ snapshot อ้างถึงและบันทึก checkpoint ก่อนลบ ZIP ออกจาก R2. รายการ `skipped` ระบุแพ็กเกจที่ยังเก็บไว้หรือมีแถว metadata ที่ต้องตรวจหลังลบ.

ระยะเก็บแพ็กเกจคือช่วงที่ Desktop ใช้ดึงประวัติแบบ incremental. กำหนดให้ครอบคลุมช่วง offline และอายุ backup ที่ทีมยังใช้กู้คืน. หากต้องเริ่มจาก Desktop ใหม่หรือจาก backup ที่เก่ากว่าแพ็กเกจที่ยังเหลือ ให้ใช้ baseline หรือ backup ที่ครอบคลุมข้อมูลก่อนเริ่มซิงก์. Web Portal ใช้ snapshot ที่รวมประวัติที่ถูก compact แล้ว.
