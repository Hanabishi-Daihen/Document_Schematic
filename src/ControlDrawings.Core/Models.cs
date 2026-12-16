namespace ControlDrawings.Core;

public enum FileKind { Folder, Pdf, Excel, Word, Cad, Image, Other }

/// <summary>ไฟล์หรือโฟลเดอร์ในคลังแบบ — RelativePath ใช้ / คั่นเสมอ และไม่เปิดเผย path จริงบนเซิร์ฟเวอร์</summary>
public sealed record LibraryItem(string Name, string RelativePath, bool IsFolder, long Size, DateTime ModifiedUtc)
{
    public string Extension => IsFolder ? "" : Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();

    public FileKind Kind => IsFolder ? FileKind.Folder : KindOf(Extension);

    public bool CanPreview => Kind is FileKind.Pdf or FileKind.Image;

    public static FileKind KindOf(string extension) => extension.ToUpperInvariant() switch
    {
        "PDF" => FileKind.Pdf,
        "XLS" or "XLSX" or "XLSM" or "CSV" => FileKind.Excel,
        "DOC" or "DOCX" => FileKind.Word,
        "DWG" or "DXF" => FileKind.Cad,
        "PNG" or "JPG" or "JPEG" or "GIF" or "WEBP" or "BMP" => FileKind.Image,
        _ => FileKind.Other,
    };
}

public sealed record SeriesInfo(string Code, string Name, string RelativePath, int ProjectCount, DateTime ModifiedUtc);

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
