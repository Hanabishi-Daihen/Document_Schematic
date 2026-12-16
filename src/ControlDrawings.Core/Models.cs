namespace ControlDrawings.Core;

/// <summary>ตำแหน่งโฟลเดอร์กลาง เช่น \\192.168.0.26\control-ds\3 CONTROL DRAWINGS</summary>
public sealed record ShareLocation(string ShareRoot, string DocumentsFolder)
{
    public static ShareLocation Default { get; } = new(@"\\192.168.0.26\control-ds", "3 CONTROL DRAWINGS");

    public string DocumentsRoot => Path.Combine(ShareRoot, DocumentsFolder);

    /// <summary>ชื่อเครื่องหรือ IP จาก \\host\share</summary>
    public string Host
    {
        get
        {
            var trimmed = ShareRoot.TrimStart('\\', '/');
            var end = trimmed.IndexOfAny(['\\', '/']);
            return end < 0 ? trimmed : trimmed[..end];
        }
    }
}

/// <summary>บัญชี QNAP — รหัสผ่านอยู่ในหน่วยความจำเท่านั้น เวลาเก็บลงดิสก์ต้องผ่าน ICredentialStore ซึ่งเข้ารหัส</summary>
public sealed record ShareCredential(string UserName, string Password)
{
    /// <summary>แยก DOMAIN\user — ถ้าไม่ระบุ domain ใช้ชื่อเซิร์ฟเวอร์ (บัญชีภายในของ QNAP)</summary>
    public (string Domain, string User) Split(string defaultDomain)
    {
        var i = UserName.IndexOf('\\');
        return i < 0 ? (defaultDomain, UserName) : (UserName[..i], UserName[(i + 1)..]);
    }

    public override string ToString() => $"ShareCredential({UserName}, ***)";
}

public enum FileKind { Folder, Pdf, Excel, Word, Cad, Image, Other }

public sealed record FsItem(string Name, string FullPath, bool IsFolder, long Size, DateTime Modified)
{
    public string Extension => IsFolder ? "" : Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();

    public FileKind Kind => IsFolder ? FileKind.Folder : Extension switch
    {
        "PDF" => FileKind.Pdf,
        "XLS" or "XLSX" or "XLSM" or "CSV" => FileKind.Excel,
        "DOC" or "DOCX" => FileKind.Word,
        "DWG" or "DXF" => FileKind.Cad,
        "PNG" or "JPG" or "JPEG" or "TIF" or "TIFF" or "BMP" or "GIF" => FileKind.Image,
        _ => FileKind.Other,
    };

    public bool CanPreview => Kind is FileKind.Pdf or FileKind.Image;
}

public enum ShareErrorKind
{
    Unreachable,
    LogonFailed,
    AccessDenied,
    NotFound,
    CredentialConflict,
    Unknown,
}

public sealed class ShareException(ShareErrorKind kind, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public ShareErrorKind Kind { get; } = kind;
}

public enum CheckStatus { Passed, Warning, Failed }

public sealed record CheckResult(string Title, CheckStatus Status, string Detail);

public sealed record MachineInfo(string MachineName, string UserName);
