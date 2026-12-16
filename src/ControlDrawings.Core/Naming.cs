using System.Text.RegularExpressions;

namespace ControlDrawings.Core;

public static partial class Naming
{
    /// <summary>"EDPxxx Projects" → "EDP", "PPxxxxx Projects" → "PP"; ชื่ออื่นคืนชื่อเดิม</summary>
    public static string SeriesCode(string folderName)
    {
        var m = SeriesPattern().Match(folderName);
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() : folderName;
    }

    [GeneratedRegex(@"^\s*([A-Za-z]+?)x+\s+Projects?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SeriesPattern();

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{Math.Max(1, bytes / 1024)} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024d / 1024:0.0} MB",
        _ => $"{bytes / 1024d / 1024 / 1024:0.0} GB",
    };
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
