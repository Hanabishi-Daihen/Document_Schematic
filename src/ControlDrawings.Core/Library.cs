namespace ControlDrawings.Core;

/// <summary>
/// คลังแบบ = โฟลเดอร์ "3 CONTROL DRAWINGS" ที่ mount เข้ามาแบบอ่านอย่างเดียว
/// ทุก path จากผู้ใช้เป็น path สัมพัทธ์ ถูกตรวจว่าอยู่ในคลังเสมอ — คลาสนี้ไม่มีเมธอดเขียน/ลบไฟล์เลย
/// </summary>
public sealed class Library
{
    private readonly string _root;

    public Library(string rootPath, string displayName)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        DisplayName = displayName;
    }

    public string DisplayName { get; }

    public bool IsAvailable => Directory.Exists(_root);

    public IReadOnlyList<LibraryItem> List(string relativePath)
    {
        var dir = new DirectoryInfo(Resolve(relativePath));
        return Guard(() =>
        {
            if (!dir.Exists) throw new ShareException(ShareErrorKind.NotFound, ShareErrors.Describe(ShareErrorKind.NotFound));
            var items = dir.EnumerateFileSystemInfos()
                .Where(i => !IsHidden(i))
                .Select(ToItem)
                .OrderByDescending(i => i.IsFolder)
                .ThenBy(i => i.Name, NaturalStringComparer.Instance)
                .ToList();
            return items;
        });
    }

    /// <summary>ไฟล์สำหรับเปิดดู/ดาวน์โหลด (ตรวจแล้วว่าอยู่ในคลังและไม่ใช่ไฟล์ซ่อน)</summary>
    public FileInfo GetFile(string relativePath)
    {
        var file = new FileInfo(Resolve(relativePath));
        if (!file.Exists || IsHidden(file))
            throw new ShareException(ShareErrorKind.NotFound, ShareErrors.Describe(ShareErrorKind.NotFound));
        return file;
    }

    /// <summary>ไฟล์ทั้งหมดใต้โฟลเดอร์ (รวมโฟลเดอร์ย่อย) สำหรับดาวน์โหลดทั้งโฟลเดอร์เป็น zip</summary>
    public IReadOnlyList<(LibraryItem Item, FileInfo File)> FilesUnder(string relativePath)
    {
        var result = new List<(LibraryItem, FileInfo)>();
        void Walk(string rel)
        {
            foreach (var item in List(rel))
            {
                if (item.IsFolder) Walk(item.RelativePath);
                else result.Add((item, new FileInfo(Resolve(item.RelativePath))));
            }
        }
        Walk(relativePath);
        return result;
    }

    /// <summary>กลุ่มโปรเจกต์ (โฟลเดอร์ชั้นบนสุด) พร้อมจำนวนโปรเจกต์ข้างใน</summary>
    public IReadOnlyList<SeriesInfo> Series() =>
        List("").Where(i => i.IsFolder)
            .Select(i => new SeriesInfo(Naming.SeriesCode(i.Name), i.Name, i.RelativePath,
                SafeCount(i.RelativePath), i.ModifiedUtc))
            .ToList();

    public LibraryItem? Find(string relativePath)
    {
        var full = Resolve(relativePath);
        FileSystemInfo info = Directory.Exists(full) ? new DirectoryInfo(full) : new FileInfo(full);
        return info.Exists && !IsHidden(info) && full != _root ? ToItem(info) : null;
    }

    /// <summary>
    /// แปลง path สัมพัทธ์จากผู้ใช้เป็น path จริง — ปฏิเสธ path เต็ม, "..", ไฟล์ซ่อน และทุกอย่างที่หลุดออกนอกคลัง
    /// </summary>
    public string Resolve(string? relativePath)
    {
        var rel = (relativePath ?? "").Replace('\\', '/').Trim('/');
        if (rel.Length == 0) return _root;
        if (rel.Any(char.IsControl) || rel.Contains(':') || Path.IsPathRooted(rel)) throw NotFound();
        var parts = rel.Split('/');
        if (parts.Any(p => p.Length == 0 || p == "." || p == ".." || IsHiddenName(p))) throw NotFound();
        var full = Path.GetFullPath(Path.Combine([_root, .. parts]));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw NotFound();
        return full;
    }

    public static bool IsHiddenName(string name) =>
        name.StartsWith('.') || name.StartsWith('@') || name.StartsWith("~$", StringComparison.Ordinal)
        || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
        || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);

    /// <summary>ซ่อนไฟล์ระบบ, ถังขยะ QNAP (@Recycle), ไฟล์ของระบบ (.ds-system) และ symbolic link (กันการชี้ออกนอกคลัง)</summary>
    private static bool IsHidden(FileSystemInfo info) =>
        IsHiddenName(info.Name) || info.LinkTarget is not null
        || (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;

    private LibraryItem ToItem(FileSystemInfo info)
    {
        var rel = Path.GetRelativePath(_root, info.FullName).Replace(Path.DirectorySeparatorChar, '/');
        return info is DirectoryInfo
            ? new LibraryItem(info.Name, rel, true, 0, info.LastWriteTimeUtc)
            : new LibraryItem(info.Name, rel, false, ((FileInfo)info).Length, info.LastWriteTimeUtc);
    }

    private int SafeCount(string relativePath)
    {
        try
        {
            return List(relativePath).Count(i => i.IsFolder);
        }
        catch (ShareException)
        {
            return 0;
        }
    }

    private static ShareException NotFound() => new(ShareErrorKind.NotFound, ShareErrors.Describe(ShareErrorKind.NotFound));

    private static T Guard<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is not ShareException)
        {
            throw ShareErrors.Classify(ex);
        }
    }
}
