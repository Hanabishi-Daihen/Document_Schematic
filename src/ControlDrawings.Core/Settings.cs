using System.Text.Json;

namespace ControlDrawings.Core;

/// <summary>การตั้งค่าที่ผู้เขียนโปรแกรมเลือกในหน้าตั้งค่า — /config/settings.json</summary>
public sealed record AppSettings
{
    /// <summary>โฟลเดอร์กลางที่จะอ่าน (path สัมพัทธ์ใน share เช่น "3 CONTROL DRAWINGS")</summary>
    public string? RootFolder { get; init; }
    public string? ViewerUser { get; init; }
    public string? ViewerPasswordHash { get; init; }
    public string? ViewerPasswordSalt { get; init; }
    /// <summary>เพิ่มทุกครั้งที่เปลี่ยน User/Password — ทำให้เครื่องที่จำรหัสเดิมต้องใส่ใหม่</summary>
    public int CredentialVersion { get; init; }

    public bool HasViewerAccount => !string.IsNullOrEmpty(ViewerUser) && !string.IsNullOrEmpty(ViewerPasswordHash);
}

public sealed class SettingsStore(string configDir, string? defaultRootFolder)
{
    private readonly string _file = Path.Combine(configDir, "settings.json");
    private readonly object _lock = new();

    public AppSettings Load()
    {
        lock (_lock)
        {
            AppSettings? s = null;
            try
            {
                if (File.Exists(_file)) s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_file));
            }
            catch (JsonException)
            {
                s = null;
            }
            s ??= new AppSettings();
            return string.IsNullOrEmpty(s.RootFolder) ? s with { RootFolder = defaultRootFolder } : s;
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _file, true);
        }
    }

    public AppSettings SetViewerAccount(string user, string password)
    {
        if (user.Trim().Length is 0 or > 50) throw new ArgumentException("User ต้องมี 1–50 ตัวอักษร");
        if (password.Length < 6) throw new ArgumentException("Password ต้องมีอย่างน้อย 6 ตัวอักษร");
        var (hash, salt) = PasswordHasher.Hash(password);
        var s = Load();
        var updated = s with
        {
            ViewerUser = user.Trim(),
            ViewerPasswordHash = hash,
            ViewerPasswordSalt = salt,
            CredentialVersion = s.CredentialVersion + 1,
        };
        Save(updated);
        return updated;
    }

    public AppSettings SetRootFolder(string relativePath)
    {
        var updated = Load() with { RootFolder = relativePath.Replace('\\', '/').Trim('/') };
        Save(updated);
        return updated;
    }
}
