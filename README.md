# Control Drawings

เว็บสำหรับค้นหา ดู และดาวน์โหลดแบบ Control Drawings จากโฟลเดอร์กลางบน QNAP
(เช่น `\\192.168.0.26\control-ds\3 CONTROL DRAWINGS`) — **อ่านอย่างเดียว แก้ไข/ลบไม่ได้**

- ผู้ใช้เปิด `http://192.168.0.26:8090` ด้วย Edge/Chrome — ไม่ต้องติดตั้งโปรแกรม ไม่ใช้ CMD / PowerShell
- เครื่องที่ยังไม่ได้เชื่อมต่อจะขึ้นข้อความให้ใส่ **User / Password** (ครั้งแรกครั้งเดียว เบราว์เซอร์จำไว้)
- ผู้เขียนโปรแกรมเลือกโฟลเดอร์กลางและตั้ง User/Password ในหน้าตั้งค่า (**Ctrl + Shift + A**)
- ระบบสแกนโฟลเดอร์ย่อยและไฟล์ทั้งหมด ค้นหาได้ทันที (สแกนใหม่อัตโนมัติทุก 10 นาที)

| เอกสาร | เนื้อหา |
|---|---|
| [docs/INSTALL.md](docs/INSTALL.md) | ติดตั้งบน QNAP Container Station + ตั้งค่า + ทดสอบ |
| [docs/LAN_SYSTEM_DESIGN.md](docs/LAN_SYSTEM_DESIGN.md) | โครงสร้างระบบและความปลอดภัย |
| [docs/DESIGN.md](docs/DESIGN.md) | Design tokens |

## โครงสร้างโค้ด

| โฟลเดอร์ | |
|---|---|
| `src/ControlDrawings.Core` | อ่านโฟลเดอร์ (ไม่มีคำสั่งเขียน/ลบ), สแกน + ค้นหา, User/Password, การตั้งค่า |
| `src/ControlDrawings.Web` | ASP.NET Core 8 API + หน้าเว็บ (`wwwroot`, ฟอนต์ฝังในตัว ไม่ใช้ CDN) |
| `tests/ControlDrawings.Tests` | unit + web tests |

## พัฒนา

```bash
dotnet test tests/ControlDrawings.Tests
SHARE_ROOT=/path/to/control-ds CONFIG_DIR=/tmp/cd-config ADMIN_PASSWORD=changeme123 \
  dotnet run --project src/ControlDrawings.Web
```

GitHub Actions ทดสอบแล้ว build image `ghcr.io/hanabishi-daihen/document_schematic` (amd64 + arm64)
