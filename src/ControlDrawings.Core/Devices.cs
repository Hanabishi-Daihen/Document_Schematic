using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ControlDrawings.Core;

public sealed record Device(string Id, string Name, string TokenHash, DateTime CreatedUtc, DateTime LastSeenUtc, string CreatedFromIp);

/// <summary>
/// เครื่อง (เบราว์เซอร์) ที่ผู้เขียนโปรแกรมลงทะเบียนแล้ว — แทน "Login ครั้งแรกของเครื่อง"
/// เบราว์เซอร์เก็บ token แบบสุ่มไว้ใน cookie ส่วนเซิร์ฟเวอร์เก็บแค่ค่า hash ของ token ใน devices.json
/// </summary>
public sealed class DeviceRegistry
{
    private static readonly TimeSpan SeenResolution = TimeSpan.FromMinutes(10);
    private readonly string _file;
    private readonly Func<DateTime> _now;
    private readonly object _lock = new();
    private List<Device> _devices;

    public DeviceRegistry(string configDir, Func<DateTime> now)
    {
        Directory.CreateDirectory(configDir);
        _file = Path.Combine(configDir, "devices.json");
        _now = now;
        _devices = Load();
    }

    public IReadOnlyList<Device> All()
    {
        lock (_lock) return _devices.OrderBy(d => d.Name, NaturalStringComparer.Instance).ToList();
    }

    /// <returns>เครื่องใหม่ และ token ที่ต้องส่งให้เบราว์เซอร์ (ไม่ได้เก็บไว้ที่เซิร์ฟเวอร์)</returns>
    public (Device Device, string Token) Register(string name, string ip)
    {
        var cleanName = name.Trim();
        if (cleanName.Length is 0 or > 80) throw new ArgumentException("ชื่อเครื่องต้องมี 1–80 ตัวอักษร", nameof(name));
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = _now();
        var device = new Device(Guid.NewGuid().ToString("N")[..12], cleanName, Hash(token), now, now, ip);
        lock (_lock)
        {
            _devices.Add(device);
            Save();
        }
        return (device, token);
    }

    public Device? FindByToken(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var hash = Hash(token);
        lock (_lock)
        {
            var i = _devices.FindIndex(d => CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(d.TokenHash), Encoding.ASCII.GetBytes(hash)));
            if (i < 0) return null;
            var device = _devices[i];
            var now = _now();
            if (now - device.LastSeenUtc > SeenResolution)
            {
                device = device with { LastSeenUtc = now };
                _devices[i] = device;
                TrySave();
            }
            return device;
        }
    }

    public bool Revoke(string id)
    {
        lock (_lock)
        {
            var removed = _devices.RemoveAll(d => d.Id == id) > 0;
            if (removed) Save();
            return removed;
        }
    }

    public bool Rename(string id, string name)
    {
        var cleanName = name.Trim();
        if (cleanName.Length is 0 or > 80) return false;
        lock (_lock)
        {
            var i = _devices.FindIndex(d => d.Id == id);
            if (i < 0) return false;
            _devices[i] = _devices[i] with { Name = cleanName };
            Save();
            return true;
        }
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private List<Device> Load()
    {
        try
        {
            return File.Exists(_file) ? JsonSerializer.Deserialize<List<Device>>(File.ReadAllText(_file)) ?? [] : [];
        }
        catch (JsonException)
        {
            // ไฟล์เสีย: เก็บสำรองไว้แล้วเริ่มใหม่ (ทุกเครื่องต้องลงทะเบียนใหม่)
            File.Copy(_file, _file + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"), true);
            return [];
        }
    }

    private void Save()
    {
        var temp = _file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_devices, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, _file, true);
    }

    private void TrySave()
    {
        try
        {
            Save();
        }
        catch (IOException)
        {
            // เวลาใช้งานล่าสุดเป็นข้อมูลประกอบ บันทึกไม่ได้ก็ใช้งานต่อได้
        }
    }
}

/// <summary>รหัสผ่านผู้เขียนโปรแกรม + session ของหน้า Admin + กันการเดารหัส</summary>
public sealed class AdminAuth(string password, Func<DateTime> now)
{
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockoutWindow = TimeSpan.FromMinutes(10);

    private readonly byte[] _passwordHash = SHA256.HashData(Encoding.UTF8.GetBytes(password));
    private readonly Dictionary<string, DateTime> _sessions = [];
    private readonly Dictionary<string, (int Count, DateTime First)> _failures = [];
    private readonly object _lock = new();

    public bool IsConfigured { get; } = password.Length >= 8;

    public enum LoginResult { Ok, Wrong, LockedOut, NotConfigured }

    public (LoginResult Result, string? Session) Login(string? attempt, string ip)
    {
        if (!IsConfigured) return (LoginResult.NotConfigured, null);
        lock (_lock)
        {
            var t = now();
            if (_failures.TryGetValue(ip, out var f) && t - f.First < LockoutWindow && f.Count >= MaxFailures)
                return (LoginResult.LockedOut, null);

            var ok = CryptographicOperations.FixedTimeEquals(_passwordHash, SHA256.HashData(Encoding.UTF8.GetBytes(attempt ?? "")));
            if (!ok)
            {
                _failures[ip] = t - f.First < LockoutWindow ? (f.Count + 1, f.First) : (1, t);
                return (LoginResult.Wrong, null);
            }
            _failures.Remove(ip);
            foreach (var expired in _sessions.Where(s => s.Value < t).Select(s => s.Key).ToList()) _sessions.Remove(expired);
            var session = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _sessions[session] = t + SessionLifetime;
            return (LoginResult.Ok, session);
        }
    }

    public bool IsValid(string? session)
    {
        if (string.IsNullOrEmpty(session)) return false;
        lock (_lock) return _sessions.TryGetValue(session, out var exp) && exp > now();
    }

    public void Logout(string? session)
    {
        if (session is null) return;
        lock (_lock) _sessions.Remove(session);
    }
}
