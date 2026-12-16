; ตัวติดตั้ง Control Drawings — สร้างด้วย Inno Setup 6 (ฟรี)
; ไม่มีการเรียก CMD / PowerShell: ติดตั้งไฟล์, สร้าง shortcut และเปิดตัวติดตั้ง WebView2 (ถ้าเครื่องยังไม่มี) เป็น .exe โดยตรง
;
; build (ทำโดย GitHub Actions — ดู .github/workflows/build.yml):
;   ISCC.exe /DAppVersion=0.1.0 installer\ControlDrawings.iss
; ต้องมี artifacts\publish\ (ผลของ dotnet publish) และ artifacts\MicrosoftEdgeWebview2Setup.exe

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#define AppName "Control Drawings"
#define AppExe "ControlDrawings.exe"

[Setup]
AppId={{6C1C4E7B-3C58-4F7E-9D0B-2C8B5F0B7A41}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Daihen
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; ติดตั้งลง Program Files และตั้งสิทธิ์โฟลเดอร์ใน ProgramData จึงต้องใช้สิทธิ์ admin (ผู้เขียนโปรแกรม/IT เป็นคนติดตั้ง)
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts
OutputBaseFilename=ControlDrawings-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "สร้าง shortcut บน Desktop"; GroupDescription: "Shortcut:"

[Dirs]
; ที่เก็บรหัส QNAP (เข้ารหัส) และการตั้งค่าของเครื่อง — ทุกบัญชี Windows ในเครื่องเขียนได้ เพื่อให้ "Login" เป็นของเครื่อง
Name: "{commonappdata}\ControlDrawings"; Permissions: users-modify

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\artifacts\MicrosoftEdgeWebview2Setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: NeedsWebView2

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{tmp}\MicrosoftEdgeWebview2Setup.exe"; Parameters: "/silent /install"; StatusMsg: "กำลังติดตั้ง Microsoft Edge WebView2 (สำหรับดูไฟล์ PDF)..."; Check: NeedsWebView2; Flags: waituntilterminated
Filename: "{app}\{#AppExe}"; Description: "เปิด {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; ถอนโปรแกรมแล้วลบรหัส QNAP ที่บันทึกในเครื่องด้วย
Type: files; Name: "{commonappdata}\ControlDrawings\credential.dat"

[Code]
const
  WebView2Key = 'Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function HasWebView2Version(RootKey: Integer; SubKey: String): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(RootKey, SubKey, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0');
end;

{ WebView2 มีมากับ Windows 11 และ Windows 10 ที่อัปเดต Edge แล้ว — ติดตั้งเพิ่มเฉพาะเครื่องที่ยังไม่มี }
function NeedsWebView2: Boolean;
begin
  Result := not (HasWebView2Version(HKLM, 'SOFTWARE\WOW6432Node\' + WebView2Key)
    or HasWebView2Version(HKLM, 'SOFTWARE\' + WebView2Key)
    or HasWebView2Version(HKCU, 'Software\' + WebView2Key));
end;
