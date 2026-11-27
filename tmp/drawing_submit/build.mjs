import fs from 'node:fs/promises';
import {Workbook, SpreadsheetFile} from '@oai/artifact-tool';

const tasks=JSON.parse((await fs.readFile('tmp/drawing_submit/tasks.json','utf8')).replace(/^\uFEFF/,''));
const tmap=new Map(tasks.map(t=>[Number(t.ID),t]));
const rows=[];
function add(d,id,desc,task=null,note=''){ rows.push({d,id,desc,task,note}); }
function series(d,prefix,items,task){for(let i=0;i<items.length;i++)add(d,prefix+String(i+1).padStart(2,'0'),items[i],Array.isArray(task)?task[i]:task);}
add('AR','AN-01','รายการวัสดุ สัญลักษณ์ และสารบัญแบบสถาปัตยกรรม'); add('AR','AN-02','มาตรการในการก่อสร้างอาคารเพื่อป้องกันเหตุเดือดร้อน');
series('AR','A1-',['ผังบริเวณ 1','ผังบริเวณ 2'],[12,80]);
series('AR','A2-',['แปลนพื้นชั้น 1','แปลนพื้นชั้น 2','แปลนหลังคา'],[33,42,24]);
series('AR','A2C-',['แปลนฝ้าชั้น 1','แปลนฝ้าชั้น 2','แบบขยายฝ้าหลังคา CANOPY'],[37,45,29]);
add('AR','A3-01','รูปด้าน 1, รูปด้าน 2, รูปด้าน 3, รูปด้าน 4',31,'ใช้วันเริ่มงานสถาปัตยกรรมเป็นเกณฑ์เบื้องต้น');
add('AR','A4-01','รูปตัด A-A, รูปตัด B-B, รูปตัด C-C',31); add('AR','A4-02','รูปตัด D-D, รูปตัด E-E',31);
for(let i=1;i<=7;i++)add('AR','A5-'+String(i).padStart(2,'0'),'แบบขยายประตู หน้าต่าง แผ่นที่ '+i,36,'วันเริ่มติดตั้งชั้น 1; ตรวจสอบเวลาผลิต');
for(let i=1;i<=4;i++)add('AR','A6-'+String(i).padStart(2,'0'),'แบบขยายบันได แผ่นที่ '+i,30);
for(let i=1;i<=2;i++)add('AR','A7-'+String(i).padStart(2,'0'),'แบบขยายห้องน้ำ แผ่นที่ '+i,39,'ตรวจสอบงานฝังและงานตกแต่งที่เริ่มก่อน');
add('AR','A8-01','SECTION W-A, SECTION W-B',33);add('AR','A8-02','SECTION W-C, SECTION W-D',33); add('AR','A9-01','แบบขยายอาคารเก็บวัตถุไวไฟ',85);add('AR','A11-01','แบบขยายรั้วและป้ายอาคาร',84);
for(let i=1;i<=3;i++)add('AR','ID1-'+String(i).padStart(2,'0'),'แบบขยายโถงต้อนรับ แผ่นที่ '+i,35,'จับคู่เบื้องต้นกับงานตกแต่งผนัง');add('AR','ID1-04','BF1 (เคาน์เตอร์ประชาสัมพันธ์)',35,'ตรวจสอบกิจกรรมติดตั้งและเวลาผลิต');
add('STR','S0-01','สารบัญแบบ');
series('STR','S1-',['แปลนฐานราก','แปลนโครงสร้าง ชั้นล่าง','แปลนโครงสร้าง ชั้นบน','แปลนโครงสร้าง ชั้นบน (TENDONS LAY-OUT)','แปลนโครงสร้าง ชั้นบน (MILD STEELS LAY-OUT)','แปลนโครงสร้างคานหลังคา','แปลนโครงสร้าง หลังคา'],[18,26,25,25,25,22,22]);
let s2=['แบบขยายฐานราก','แบบขยายฐานราก','แบบขยายฐานราก','FOUNDATION F1622','FOUNDATION F822','FOUNDATION F922','FOUNDATION F0622','FOUNDATION F0622B','FOUNDATION F2522','FOUNDATION F16222','FOUNDATION F01622','แบบขยายเสา','แบบขยายเสา','แบบขยายคาน','แบบขยายพื้น','แบบขยายพื้น','แบบขยายบันได','แบบขยายโครงสร้าง','แบบขยายการยึดคาน B26 และการยึดคานเหล็ก SB6','แบบขยาย FLAT SLAB','แบบขยาย TRUSS #1,1A,2,3','แบบขยาย TRUSS #3L,2P,3P','แบบขยาย TRUSS #1C,1D','แบบขยาย TRUSS #4,#4A,#5,#5A','แบบขยาย TRUSS #6@GUTTER','แบบขยาย TRUSS EPF','แบบขยาย TRUSS EPF','แบบขยายโครงสร้าง','แบบขยายโครงสร้าง'];
for(let i=1;i<=29;i++)add('STR',i===10?'S2-010':'S2-'+String(i).padStart(2,'0'),s2[i-1],i<=11?20:i<=14?21:i<=16?25:i===17?30:i<=19?21:i===20?25:i<=27?22:null,i>=28?'ตรวจสอบกิจกรรมที่เกี่ยวข้องจากแบบ':'');
add('STR','SL-01','LAY-OUT STRUCTURE PLAN',80);add('STR','SL-02','แบบขยายพื้น RC.ROAD, แบบขยาย รั้ว C',83,'ตรวจสอบว่ามีแผ่น SL-02 ในชุดไฟล์ที่ได้รับ');
const ee=['LIST OF DRAWING & ELECTRICAL SYSTEM SYMBOLS','ELECTRICAL SINGLE LINE DIAGRAM 1','ELECTRICAL SINGLE LINE DIAGRAM 2','LOAD SCHEDULE 1','LOAD SCHEDULE 2','ELECTRICAL RISER DIAGRAM','FIRE ALARM SYSTEM RISER DIAGRAM','COMPUTER CABLING SYSTEM RISER DIAGRAM','CCTV & ACCESS CONTROL SYSTEM RISER DIAGRAM']; series('EE','EE-GN-',ee,[null,64,64,64,64,64,64,64,64]);
series('EE','EE-MP-',['แบบเมนระบบไฟฟ้า เข้าอาคาร','แบบเมนระบบสื่อสาร เข้าอาคาร'],[64,64]);
const eed=['แบบงานระบบแสงสว่าง','แบบงานระบบเต้ารับไฟฟ้า','แบบงานระบบสายสัญญาณคอมพิวเตอร์','แบบงานระบบไฟแสงสว่างฉุกเฉินและป้ายไฟทางออกฉุกเฉิน','แบบงานระบบแจ้งเหตุเพลิงไหม้','แบบเมนไฟฟ้าจ่ายระบบปรับอากาศและระบายอากาศ','แบบงานระบบโทรทัศน์วงจรปิดและระบบควบคุมการเข้า-ออก'];
for(let i=1;i<=7;i++)for(let f=1;f<=2;f++)add('EE',`EE-${String(i).padStart(2,'0')}-0${f}`,eed[i-1]+' ชั้น '+f,64,'ใช้งานเดินท่อร้อยสายเป็นเกณฑ์เบื้องต้น');add('EE','EE-08-01','แบบงานระบบป้องกันฟ้าผ่า ชั้นหลังคา',24,'วันเริ่มงานหลังคาเป็นเกณฑ์เบื้องต้น ตรวจสอบลำดับติดตั้ง');
rows.find(r=>r.id==='EE-07-02').desc='แบบงานระบบโทรทัศน์วงจรปิด ชั้น 2';
add('SN','SN-01','LIST OF DRAWING & SYMBOLS AND ABBREVIATIONS');add('SN','SN-02','SANITARY RISER DIAGRAM',51);add('SN','SN-03','FIRE PROTECTION RISER DIAGRAM AND EQUIPMENT LIST FOR SANITARY SYSTEM',51);
series('SN','SN-1-',['WATER SUPPLY SYSTEM SITE PLAN','1st FLOOR WATER SUPPLY PLAN','2nd FLOOR WATER SUPPLY PLAN'],51);
series('SN','SN-2-',['STORM DRAINAGE SYSTEM SITE PLAN','1st FLOOR SANITARY DRAINAGE PLAN','2nd FLOOR SANITARY DRAINAGE PLAN','ROOF FLOOR SANITARY DRAINAGE PLAN'],[82,51,51,51]);
series('SN','SN-3-',['ENLARGED TOILET PLAN','ENLARGED WATER STORAGE TANK, SEPTIC TANK WWT-102 AND GREASE TRAP DETAILS','ENLARGED SEPTIC TANK WWT-101'],[51,51,51]);
series('SN','SN-4-',['FIRE PROTECTION SYSTEM SITE PLAN','1st FLOOR FIRE HOSE CABINET PLAN','1st FLOOR PORTABLE FIRE EXTINGUISHER PLAN','2nd FLOOR PORTABLE FIRE EXTINGUISHER PLAN'],59);
add('SN','SN-5-01','FOAM FIRE SUPPRESSION SYSTEM SCHEMATIC & LAYOUT PLAN',61,'ตรวจสอบเวลาผลิตและส่งอุปกรณ์');series('SN','SN-9-',['TYPICAL DETAILS - 1','TYPICAL DETAILS - 2','TYPICAL DETAILS - 3'],51);
add('ME','ME-01','LIST OF DRAWING & SYMBOLS AND ABBREVIATIONS');series('ME','ME-1-',['AIR CONDITIONING AND VENTILATION EQUIPMENT LIST','1st FLOOR AIR CONDITIONING PLAN','2nd FLOOR AIR CONDITIONING PLAN (1/2)','2nd FLOOR AIR CONDITIONING PLAN (2/2)','1st FLOOR VENTILATION PLAN','2nd FLOOR VENTILATION PLAN'],73);
series('ME','ME-2-',['CHILLER EQUIPMENT LIST & SINGLE LINE DIAGRAM AND CMS POINT LIST SCHEDULE','CHILLER PLANT SCHEMATIC DIAGRAM & LAYOUT PLAN'],76);
add('ME','ME-3-01','COOLING WATER PLANT SCHEMATIC DIAGRAM & LAYOUT PLAN',75);add('ME','ME-4-01','AIR COMPRESSED SCHEMATIC DIAGRAM & LAYOUT PLAN',77);series('ME','ME-5-',['BOILER EQUIPMENT LIST & ELECTRIC SINGLE LINE DIAGRAM','BOILER SCHEMATIC DIAGRAM & LAYOUT PLAN'],78);add('ME','ME-6-01','AIR TREATMENT SCHEMATIC DIAGRAM & LAYOUT PLAN',74);series('ME','ME-9-',['TYPICAL DETAILS - 1','TYPICAL DETAILS - 2','TYPICAL DETAILS - 3','TYPICAL DETAILS - 4'],73);
add('SN','COORD-SN-UG','Sleeve / Blockout งานสุขาภิบาล ฐานรากและใต้ดิน',20,'รายการประสานเพิ่ม ไม่ใช่เลขแผ่น IFC; ตรวจสอบก่อนขุด เท และถม');add('ME','COORD-ME-UG','Sleeve / Blockout งานเครื่องกล ฐานรากและใต้ดิน',20,'รายการประสานเพิ่ม ไม่ใช่เลขแผ่น IFC; ตรวจสอบก่อนขุด เท และถม');add('SN','COORD-SN','Sleeve / Blockout งานสุขาภิบาล ส่วนที่เหลือ',50,'รายการประสานเพิ่ม; อ้างอิงวันเริ่มในแผน');add('ME','COORD-ME','Sleeve / Blockout งานเครื่องกล ส่วนที่เหลือ',72,'รายการประสานเพิ่ม; อ้างอิงวันเริ่มในแผน');

const holidayStrings=['2026-01-01','2026-01-02','2026-03-03','2026-04-13','2026-04-14','2026-04-15','2026-05-01','2026-06-01','2026-06-03','2026-07-28','2026-08-12','2026-10-13','2026-10-23','2026-12-05','2026-12-31','2027-01-01','2027-02-22','2027-04-06','2027-04-13','2027-04-14','2027-04-15','2027-05-01','2027-05-20','2027-06-03','2027-07-19','2027-07-28','2027-08-12','2027-10-13','2027-12-06','2027-12-31'];
const holidays=new Set(holidayStrings);const date=s=>new Date(s.slice(0,10)+'T00:00:00Z');const iso=d=>d.toISOString().slice(0,10);const work=d=>d.getUTCDay()!==0&&!holidays.has(iso(d));const shift=(d,n)=>new Date(d.getTime()+n*864e5);const serial=d=>(d.getTime()-Date.UTC(1899,11,30))/864e5;
function plan(start){let send=shift(start,-14);while(!work(send))send=shift(send,-1);let approval=shift(send,7);while(!work(approval))approval=shift(approval,1);return [send,approval];}
const wb=Workbook.create();let sh=wb.worksheets.add('Drawing Submit');let cal=wb.worksheets.add('Calendar');let source=wb.worksheets.add('Construction Tasks');let guide=wb.worksheets.add('Read Me');
const header=['No.','Discipline','Sheet No. / Ref.','Description','Task ID','กิจกรรมอ้างอิง','เริ่มงานตามแผน','ส่งครั้งแรกตามแผน','Consult อนุมัติคาดการณ์','ตรวจสอบ','สถานะ','ส่งจริง','อนุมัติจริง','หมายเหตุ'];
sh.getRange('A1:N1').values=[header];
const data=rows.map((r,i)=>{let t=tmap.get(r.task);let start=t?date(t.Start):null;let p=start?plan(start):null;return [i+1,r.d,r.id,r.desc,r.task??null,t?.Name??'แบบอ้างอิง / ไม่กำหนดกิจกรรม',start?serial(start):null,p?serial(p[0]):null,p?serial(p[1]):null,!p?'ตรวจสอบความจำเป็น':p[1]>=start?'อนุมัติไม่ก่อนเริ่มงาน':'ตรวจสอบการจับคู่','ยังไม่ส่ง',null,null,r.note|| (r.task?'วันเริ่มเป็นการจับคู่เบื้องต้น':'แบบอ้างอิง; ยืนยันว่าต้องส่งหรือไม่')];});
sh.getRangeByIndexes(1,0,data.length,14).values=data;
sh.getRange(`G2:I${data.length+1}`).setNumberFormat('dd mmm yyyy');sh.getRange(`L2:M${data.length+1}`).setNumberFormat('dd mmm yyyy');
cal.getRange('A1:B1').values=[['วันหยุดบริษัท','แหล่งข้อมูล']];cal.getRangeByIndexes(1,0,holidayStrings.length,2).values=holidayStrings.map(s=>[serial(date(s)),s.slice(0,4)==='2026'?'PublicHolidays2026.pdf':'PublicHolidays2027.pdf']);cal.getRange('A2:A31').setNumberFormat('dd mmm yyyy');
source.getRange('A1:E1').values=[['Task ID','Activity','Start','Finish','Summary']];source.getRangeByIndexes(1,0,tasks.length,5).values=tasks.map(t=>[Number(t.ID),t.Name,serial(date(t.Start)),serial(date(t.Finish)),t.Summary==='1'?'Yes':'No']);source.getRange(`C2:D${tasks.length+1}`).setNumberFormat('dd mmm yyyy');
guide.getRange('A1:B14').values=[['B14 Drawing Submittal Schedule',''],['หลักเกณฑ์','รายละเอียด'],['ประเภทแผน','ร่าง: สารบัญแบบก่อสร้างเป็นรายการอ้างอิงรายแผ่น; ไม่ใช่เลข Shop Drawing ที่ออกจริง'],['กำหนดส่ง','14 วันปฏิทินก่อนเริ่มงาน; ถ้าตรงวันหยุดเลื่อนไปวันทำงานก่อนหน้า'],['การตรวจ','7 วันปฏิทินหลังส่ง; ถ้าครบกำหนดวันหยุดเลื่อนไปวันทำงานถัดไป'],['วันทำงาน','จันทร์-เสาร์ ยกเว้นวันหยุดบริษัทในชีต Calendar'],['การปรับแผน','วันที่คำนวณไว้เป็นค่าคงที่ ต้องคำนวณใหม่หากแก้กิจกรรมหรือวันหยุด'],['การจับคู่','Task ID เป็นการจับคู่เบื้องต้น; ตรวจสอบก่อนนำไปควบคุมงานจริง'],['Sleeve / Blockout','แยกรายการฐานรากและใต้ดิน; ส่วนที่เหลือใช้วันเริ่มแผนเดิม'],['กำหนดผลิต','ยังไม่รวมเวลาจัดซื้อ ผลิต ส่งมอบ หรือรอบแก้ไขส่งซ้ำ'],['สถานะ','ยังไม่ส่งทุกรายการ ณ จัดทำแผน'],['แหล่งแบบ','AR, S, EE และ SN ME For Construction 08.10.2026'],['แหล่งแผน','Proposed Construction Schedule-TN-85288.xml'],['วันหยุด','PublicHolidays2026.pdf และ PublicHolidays2027.pdf']];
for(const s of [sh,cal,source,guide]){s.showGridLines=false;s.freezePanes.freezeRows(1);s.getRange('A1:N1').format.fill='#0F6CBD';s.getRange('A1:N1').format.font.color='#FFFFFF';s.getRange('A1:N1').format.font.bold=true;s.getRange('A1:N1').format.rowHeight=30;}
sh.getRange('A:A').format.columnWidth=7;sh.getRange('B:C').format.columnWidth=16;sh.getRange('D:D').format.columnWidth=58;sh.getRange('E:E').format.columnWidth=10;sh.getRange('F:F').format.columnWidth=46;sh.getRange('G:I').format.columnWidth=19;sh.getRange('J:K').format.columnWidth=24;sh.getRange('L:M').format.columnWidth=17;sh.getRange('N:N').format.columnWidth=56;sh.getRange(`A2:N${data.length+1}`).format.rowHeight=22;
cal.getRange('A:B').format.columnWidth=25;source.getRange('A:A').format.columnWidth=12;source.getRange('B:B').format.columnWidth=65;source.getRange('C:E').format.columnWidth=18;guide.getRange('A:A').format.columnWidth=27;guide.getRange('B:B').format.columnWidth=105;guide.getRange('A1:B14').format.rowHeight=25;
sh.tables.add(`A1:N${data.length+1}`,true,'DrawingRegister');
wb.recalculate();
console.log('rows',rows.length,'by discipline',Object.fromEntries(['AR','STR','EE','SN','ME'].map(d=>[d,rows.filter(r=>r.d===d).length])),'without mapping',rows.filter(r=>!r.task).length);
console.log((await wb.inspect({kind:'table',range:'Drawing Submit!A1:N5',include:'values',tableMaxRows:5,tableMaxCols:14})).ndjson);
await fs.mkdir('outputs/b14_drawing_submit',{recursive:true});
await (await SpreadsheetFile.exportXlsx(wb)).save('outputs/b14_drawing_submit/B14_Drawing_Submittal_Plan.xlsx');
for(const [name,range] of [['Drawing Submit','A1:I8'],['Calendar','A1:B10'],['Construction Tasks','A1:E8'],['Read Me','A1:B14']]){try{let b=await wb.render({sheetName:name,range,scale:1,format:'png'});await fs.writeFile(`tmp/drawing_submit/${name.replaceAll(' ','_')}.png`,new Uint8Array(await b.arrayBuffer()));}catch(e){console.log('render',name,String(e));}}
