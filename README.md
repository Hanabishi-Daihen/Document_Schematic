# Document Schematic — Control Drawings Viewer

โปรแกรม Windows ให้ทุกคนในบริษัท **ดูและดาวน์โหลด** แบบจากโฟลเดอร์กลาง `\\192.168.0.26\control-ds\3 CONTROL DRAWINGS` (QNAP) แบบ **อ่านอย่างเดียว**

- Login ครั้งแรกโดยผู้เขียนโปรแกรม บันทึกรหัสผ่านแบบเข้ารหัสในเครื่อง — เครื่องที่ยังไม่เคยตั้งค่าแจ้ง "ยังไม่ได้ Login เข้าระบบ ให้ติดต่อผู้เขียนโปรแกรม"
- ใช้งานได้โดยไม่ต้องใช้ CMD / PowerShell
- History การเพิ่ม / แก้ไข / ลบ / เปลี่ยนชื่อไฟล์ในโฟลเดอร์กลาง (Phase 2)
- ขอแบบที่ไม่มีในระบบผ่าน Outlook พร้อมแบบฟอร์ม (Phase 3)

## เอกสาร
- **ติดตั้งและทดสอบ:** [docs/INSTALL.md](docs/INSTALL.md)
- **การออกแบบระบบ:** [docs/LAN_SYSTEM_DESIGN.md](docs/LAN_SYSTEM_DESIGN.md)
- **UX/UI (คลิกได้):** https://claude.ai/artifact/LiC79aUGVEd6tDhNG6Gsuz
- **Design tokens (สี/ตัวอักษร):** [docs/DESIGN.md](docs/DESIGN.md)

## โครงสร้างโค้ด

| โฟลเดอร์ | เนื้อหา |
|---|---|
| `src/ControlDrawings.Core` | ตรรกะทั้งหมด (ViewModel, การเชื่อมต่อ, เรียกดูไฟล์, ดาวน์โหลด) — ไม่ผูกกับ Windows ทดสอบได้ทุกระบบ |
| `src/ControlDrawings.Platform` | Windows API: เข้ารหัสรหัสผ่าน (DPAPI), เชื่อมต่อ QNAP เฉพาะโปรแกรม (`LogonUser` NEW_CREDENTIALS), ล้างการเชื่อมต่อเดิม |
| `src/ControlDrawings.App` | หน้าจอ WPF (.NET 8) + ตัวดู PDF (WebView2) |
| `tests/ControlDrawings.Core.Tests` | ทดสอบด้วยโฟลเดอร์จำลองแทน QNAP |
| `installer/ControlDrawings.iss` | ตัวติดตั้ง (Inno Setup) |
| `.github/workflows/build.yml` | สร้างตัวติดตั้งบน GitHub (Windows) |

## นักพัฒนา

```bash
dotnet test tests/ControlDrawings.Core.Tests   # ทดสอบ (Linux/macOS/Windows)
dotnet build src/ControlDrawings.App           # ต้องใช้ Windows หรือ .NET SDK ของ Microsoft
```
