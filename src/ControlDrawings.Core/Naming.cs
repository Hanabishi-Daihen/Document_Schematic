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

/// <summary>อีเมลที่จะเปิดใน Outlook ให้ผู้ใช้ตรวจแล้วกดส่งเอง</summary>
public sealed record MailDraft(string To, string Subject, string Body)
{
    /// <summary>mailto: ใช้ได้ทั้ง Outlook classic และ Outlook (new) — ข้อความธรรมดา</summary>
    public Uri ToMailtoUri() => new(
        $"mailto:{Uri.EscapeDataString(To).Replace("%40", "@")}?subject={Uri.EscapeDataString(Subject)}&body={Uri.EscapeDataString(Body.Replace("\r\n", "\n").Replace("\n", "\r\n"))}");

    public static MailDraft NotLoggedIn(string authorEmail, MachineInfo machine) => new(
        authorEmail,
        $"[Control Drawings] ขอตั้งค่าเครื่อง {machine.MachineName}",
        $"เรียน ผู้เขียนโปรแกรม\n\nเครื่องนี้ยังไม่ได้ Login เข้าระบบ Control Drawings รบกวนตั้งค่าให้ด้วยครับ/ค่ะ\n\n" +
        $"ชื่อเครื่อง: {machine.MachineName}\nผู้ใช้ Windows: {machine.UserName}\n");
}
