# Document Schematic — Control Drawings

เว็บสำหรับทุกคนในบริษัท **ดูและดาวน์โหลด** แบบจากคลังกลาง `\\192.168.0.26\control-ds\3 CONTROL DRAWINGS` แบบ **อ่านอย่างเดียว**
รันบน QNAP (Container Station) — ผู้ใช้เปิดผ่าน Edge/Chrome ที่ `http://192.168.0.26:8090` ไม่ต้องติดตั้งโปรแกรม ไม่ใช้ CMD/PowerShell

- เครื่อง (เบราว์เซอร์) ต้องให้ผู้เขียนโปรแกรมลงทะเบียนครั้งแรก — เครื่องที่ยังไม่ลงทะเบียนแจ้ง "ยังไม่ได้ Login เข้าระบบ ให้ติดต่อผู้เขียนโปรแกรม"
- คลังแบบ mount แบบอ่านอย่างเดียว — แก้ไข/ลบไม่ได้จริง และผู้ใช้ไม่ต้องรู้รหัส QNAP
- ดู PDF ในหน้าเว็บ, ดาวน์โหลดไฟล์หรือทั้งโฟลเดอร์ (.zip)
- History การเพิ่ม / แก้ไข / ลบไฟล์ (Phase 2) · ขอแบบผ่าน Outlook (Phase 3)

## เอกสาร
- **ติดตั้งและทดสอบ:** [docs/INSTALL.md](docs/INSTALL.md)
- **การออกแบบระบบ:** [docs/LAN_SYSTEM_DESIGN.md](docs/LAN_SYSTEM_DESIGN.md)
- **UX/UI (คลิกได้):** https://claude.ai/artifact/LiC79aUGVEd6tDhNG6Gsuz
- **Design tokens:** [docs/DESIGN.md](docs/DESIGN.md)

## โครงสร้างโค้ด

| โฟลเดอร์ | เนื้อหา |
|---|---|
| `src/ControlDrawings.Core` | อ่านคลังแบบอย่างปลอดภัย (กัน path หลุดออกนอกคลัง, ซ่อนไฟล์ระบบ), ลงทะเบียนเครื่อง, รหัสผ่านผู้ดูแล |
| `src/ControlDrawings.Web` | เว็บเซิร์ฟเวอร์ ASP.NET Core 8 + หน้าเว็บ (`wwwroot`: HTML/CSS/JS ล้วน ฟอนต์ฝังในตัว ไม่ใช้ CDN) |
| `tests/ControlDrawings.Tests` | ทดสอบ Core และเว็บทั้งระบบ |
| `Dockerfile`, `compose.yaml` | container สำหรับ QNAP |
| `.github/workflows/build.yml` | ทดสอบ + สร้าง image (`ghcr.io/hanabishi-daihen/document_schematic`) |

## นักพัฒนา

```bash
dotnet test tests/ControlDrawings.Tests
LIBRARY_ROOT=/path/to/drawings CONFIG_DIR=/tmp/cd ADMIN_PASSWORD=dev-password dotnet run --project src/ControlDrawings.Web
```
