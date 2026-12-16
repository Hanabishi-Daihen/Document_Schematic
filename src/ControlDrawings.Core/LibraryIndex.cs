namespace ControlDrawings.Core;

/// <summary>ผลการสแกนโฟลเดอร์กลาง: ไฟล์และโฟลเดอร์ย่อยทั้งหมด สำหรับค้นหา</summary>
public sealed class LibraryIndex
{
    private LibraryIndex(IReadOnlyList<LibraryItem> items, DateTime scannedAtUtc, string? error)
    {
        Items = items;
        ScannedAtUtc = scannedAtUtc;
        Error = error;
    }

    public IReadOnlyList<LibraryItem> Items { get; }
    public DateTime ScannedAtUtc { get; }
    public string? Error { get; }
    public int FileCount => Items.Count(i => !i.IsFolder);
    public int FolderCount => Items.Count(i => i.IsFolder);

    public static LibraryIndex Empty { get; } = new([], DateTime.MinValue, null);

    public static LibraryIndex Scan(Library library, DateTime now, CancellationToken ct = default)
    {
        var items = new List<LibraryItem>();
        var pending = new Stack<string>();
        pending.Push("");
        try
        {
            while (pending.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var item in library.List(pending.Pop()))
                {
                    items.Add(item);
                    if (item.IsFolder) pending.Push(item.RelativePath);
                }
            }
            return new LibraryIndex(items, now, null);
        }
        catch (ShareException ex)
        {
            return new LibraryIndex(items, now, ex.Message);
        }
    }

    /// <summary>ค้นจากชื่อและตำแหน่ง ไม่สนตัวพิมพ์เล็ก/ใหญ่ ช่องว่าง ขีด หรือจุด — "edp 0009" เจอ "EDP-0009"</summary>
    public IReadOnlyList<LibraryItem> Search(string query, int max = 200)
    {
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Normalize).Where(t => t.Length > 0).ToList();
        if (terms.Count == 0) return [];
        var joined = Normalize(query);
        return Items
            .Select(i => (Item: i, Name: Normalize(i.Name), Path: Normalize(i.RelativePath)))
            .Where(x => terms.All(t => x.Path.Contains(t)) || x.Path.Contains(joined))
            .OrderByDescending(x => x.Name.Contains(joined))
            .ThenBy(x => x.Item.IsFolder)
            .ThenBy(x => x.Item.Name, NaturalStringComparer.Instance)
            .Take(max)
            .Select(x => x.Item)
            .ToList();
    }

    public static string Normalize(string s) =>
        new(s.ToLowerInvariant().Where(c => !char.IsWhiteSpace(c) && c is not '-' and not '_' and not '.').ToArray());
}
