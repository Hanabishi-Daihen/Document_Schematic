using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ControlDrawings.Core;

/// <summary>ตำแหน่งไฟล์ของโปรแกรมในเครื่อง</summary>
public sealed record AppPaths(string MachineDataDir, string UserDataDir)
{
    public static AppPaths ForCurrentUser() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ControlDrawings"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControlDrawings"));

    public string CredentialFile => Path.Combine(MachineDataDir, "credential.dat");
    public string SettingsFile => Path.Combine(MachineDataDir, "settings.json");
    public string RecentFile => Path.Combine(UserDataDir, "recent.json");
    public string CacheDir => Path.Combine(UserDataDir, "cache");
    public string WebViewDataDir => Path.Combine(UserDataDir, "webview");
}

public static class LocalFiles
{
    /// <summary>แทนที่ไฟล์ปลายทาง (ล้าง read-only ของไฟล์เดิมก่อน)</summary>
    public static void ReplaceWith(string source, string destination)
    {
        if (File.Exists(destination))
        {
            File.SetAttributes(destination, FileAttributes.Normal);
            File.Delete(destination);
        }
        File.Move(source, destination);
    }

    /// <summary>ชื่อไฟล์ที่ยังไม่มีในโฟลเดอร์: "a.pdf" → "a (1).pdf"</summary>
    public static string UniquePath(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var n = 1; ; n++)
        {
            path = Path.Combine(folder, $"{stem} ({n}){ext}");
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
        }
    }

    public static T? ReadJson<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
        ReplaceWith(temp, path);
    }
}

/// <summary>การตั้งค่าของเครื่อง (ไม่มีความลับ) — C:\ProgramData\ControlDrawings\settings.json</summary>
public sealed record AppSettings
{
    public string ShareRoot { get; init; } = ShareLocation.Default.ShareRoot;
    public string DocumentsFolder { get; init; } = ShareLocation.Default.DocumentsFolder;
    public string AuthorEmail { get; init; } = "premwit@daihen.co.th";

    public ShareLocation Location => new(ShareRoot, DocumentsFolder);
}

public sealed class SettingsStore(AppPaths paths)
{
    public AppSettings Load() => LocalFiles.ReadJson<AppSettings>(paths.SettingsFile) ?? new AppSettings();

    public void Save(AppSettings settings) => LocalFiles.WriteJson(paths.SettingsFile, settings);
}

/// <summary>
/// สำเนาไฟล์ในเครื่องสำหรับดูตัวอย่าง/เปิดด้วยโปรแกรมอื่น — ตั้งเป็น read-only และใช้ซ้ำถ้าต้นฉบับไม่เปลี่ยน
/// </summary>
public sealed class PreviewCache(AppPaths paths, IShareAccess share)
{
    public string PathFor(FsItem item)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.FullPath.ToUpperInvariant())))[..16];
        return Path.Combine(paths.CacheDir, hash, item.Name);
    }

    public bool IsFresh(FsItem item)
    {
        var local = new FileInfo(PathFor(item));
        return local.Exists && local.Length == item.Size && local.LastWriteTime == item.Modified;
    }

    public async Task<string> GetLocalCopyAsync(FsItem item, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var path = PathFor(item);
        if (!IsFresh(item))
        {
            await share.CopyToLocalAsync(item.FullPath, path, progress, ct);
            File.SetAttributes(path, FileAttributes.ReadOnly);
        }
        return path;
    }
}

public sealed record RecentFile(string Name, string FullPath, string FolderPath, DateTime OpenedAt);

/// <summary>ไฟล์ที่เปิดล่าสุดในเครื่องนี้ (ของผู้ใช้ Windows คนนี้)</summary>
public sealed class RecentFilesStore(AppPaths paths, int max = 8)
{
    public IReadOnlyList<RecentFile> Load() => LocalFiles.ReadJson<List<RecentFile>>(paths.RecentFile) ?? [];

    public IReadOnlyList<RecentFile> Add(FsItem item, string folderPath, DateTime now)
    {
        var list = Load().Where(r => !string.Equals(r.FullPath, item.FullPath, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Insert(0, new RecentFile(item.Name, item.FullPath, folderPath, now));
        var trimmed = list.Take(max).ToList();
        try
        {
            LocalFiles.WriteJson(paths.RecentFile, trimmed);
        }
        catch (IOException)
        {
            // รายการล่าสุดเป็นแค่ความสะดวก บันทึกไม่ได้ก็ใช้งานต่อได้
        }
        return trimmed;
    }
}
