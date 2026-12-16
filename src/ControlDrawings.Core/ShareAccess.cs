namespace ControlDrawings.Core;

public interface IShareAccess
{
    Task<IReadOnlyList<FsItem>> ListAsync(string folder, CancellationToken ct = default);

    /// <summary>คัดลอกไฟล์จากโฟลเดอร์กลางมาไว้ในเครื่อง (เปิดต้นฉบับแบบอ่านอย่างเดียวเสมอ)</summary>
    Task CopyToLocalAsync(string sourcePath, string destinationPath, IProgress<double>? progress = null,
        CancellationToken ct = default);
}

/// <summary>
/// อ่านโฟลเดอร์กลางผ่าน System.IO ภายใน INetworkContext — ไม่มีเมธอดลบ/เขียน/เปลี่ยนชื่อไฟล์บนเซิร์ฟเวอร์เลย
/// </summary>
public sealed class FileSystemShareAccess(INetworkContext context) : IShareAccess
{
    private const int BufferSize = 1 << 20;

    public Task<IReadOnlyList<FsItem>> ListAsync(string folder, CancellationToken ct = default) =>
        Task.Run(() => Guard(() => context.Run<IReadOnlyList<FsItem>>(() =>
        {
            var dir = new DirectoryInfo(folder);
            var items = new List<FsItem>();
            foreach (var info in dir.EnumerateFileSystemInfos())
            {
                ct.ThrowIfCancellationRequested();
                if (IsHidden(info)) continue;
                items.Add(info is DirectoryInfo
                    ? new FsItem(info.Name, info.FullName, true, 0, info.LastWriteTime)
                    : new FsItem(info.Name, info.FullName, false, ((FileInfo)info).Length, info.LastWriteTime));
            }
            return SortForDisplay(items);
        })), ct);

    public Task CopyToLocalAsync(string sourcePath, string destinationPath, IProgress<double>? progress = null,
        CancellationToken ct = default) =>
        Task.Run(() => Guard(() => context.Run(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            var temp = destinationPath + ".part";
            using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                       BufferSize, FileOptions.SequentialScan))
            using (var dst = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize))
            {
                var total = src.Length;
                var buffer = new byte[BufferSize];
                long done = 0;
                int read;
                while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    dst.Write(buffer, 0, read);
                    done += read;
                    progress?.Report(total == 0 ? 1 : (double)done / total);
                }
            }
            LocalFiles.ReplaceWith(temp, destinationPath);
            File.SetLastWriteTime(destinationPath, File.GetLastWriteTime(sourcePath));
            progress?.Report(1);
            return true;
        })), ct);

    public static IReadOnlyList<FsItem> SortForDisplay(IEnumerable<FsItem> items) =>
        items.OrderByDescending(i => i.IsFolder)
            .ThenBy(i => i.Name, NaturalStringComparer.Instance)
            .ToList();

    /// <summary>ซ่อนไฟล์ระบบ, ถังขยะของ QNAP (@Recycle) และไฟล์ของโปรแกรมนี้ (.ds-system)</summary>
    public static bool IsHidden(FileSystemInfo info) =>
        IsHiddenName(info.Name) || (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;

    public static bool IsHiddenName(string name) =>
        name.StartsWith('.') || name.StartsWith('@') || name.StartsWith("~$", StringComparison.Ordinal)
        || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
        || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);

    private static T Guard<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw ShareErrors.Classify(ex);
        }
    }
}

/// <summary>เรียงชื่อแบบที่คนอ่าน: EDP0009 ก่อน EDP0010, Rev.2 ก่อน Rev.10</summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static NaturalStringComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                int si = i, sj = j;
                while (i < x.Length && char.IsDigit(x[i])) i++;
                while (j < y.Length && char.IsDigit(y[j])) j++;
                var a = x[si..i].TrimStart('0');
                var b = y[sj..j].TrimStart('0');
                var c = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
                if (c != 0) return c;
            }
            else
            {
                var c = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                if (c != 0) return c;
                i++;
                j++;
            }
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
