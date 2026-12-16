using System.Security.Cryptography;
using System.Text;

namespace ControlDrawings.Core;

public enum LoginResult { Ok, Wrong, LockedOut, NotConfigured }

/// <summary>กันการเดารหัส: ผิด 5 ครั้งภายใน 10 นาที ล็อก IP นั้น 10 นาที</summary>
public sealed class LoginThrottle(Func<DateTime> now, int maxFailures = 5)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private readonly Dictionary<string, (int Count, DateTime First)> _failures = [];
    private readonly object _lock = new();

    public bool IsLocked(string key)
    {
        lock (_lock)
            return _failures.TryGetValue(key, out var f) && now() - f.First < Window && f.Count >= maxFailures;
    }

    public void Fail(string key)
    {
        lock (_lock)
        {
            var t = now();
            _failures[key] = _failures.TryGetValue(key, out var f) && t - f.First < Window ? (f.Count + 1, f.First) : (1, t);
        }
    }

    public void Succeed(string key)
    {
        lock (_lock) _failures.Remove(key);
    }
}

/// <summary>รหัสผ่านผู้เขียนโปรแกรม (ตั้งใน compose.yaml) + session ของหน้าตั้งค่า</summary>
public sealed class AdminAuth(string password, Func<DateTime> now)
{
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);
    private readonly byte[] _passwordHash = SHA256.HashData(Encoding.UTF8.GetBytes(password));
    private readonly Dictionary<string, DateTime> _sessions = [];
    private readonly LoginThrottle _throttle = new(now);
    private readonly object _lock = new();

    public bool IsConfigured { get; } = password.Length >= 8;

    public (LoginResult Result, string? Session) Login(string? attempt, string ip)
    {
        if (!IsConfigured) return (LoginResult.NotConfigured, null);
        if (_throttle.IsLocked(ip)) return (LoginResult.LockedOut, null);
        if (!CryptographicOperations.FixedTimeEquals(_passwordHash, SHA256.HashData(Encoding.UTF8.GetBytes(attempt ?? ""))))
        {
            _throttle.Fail(ip);
            return (LoginResult.Wrong, null);
        }
        _throttle.Succeed(ip);
        lock (_lock)
        {
            var t = now();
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

public static class PasswordHasher
{
    private const int Iterations = 100_000;

    public static (string Hash, string Salt) Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return (Convert.ToBase64String(Derive(password, salt)), Convert.ToBase64String(salt));
    }

    public static bool Verify(string password, string hash, string salt)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(Derive(password, Convert.FromBase64String(salt)), Convert.FromBase64String(hash));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
}

/// <summary>
/// User/Password สำหรับเข้าดูคลังแบบ (ตั้งในหน้าตั้งค่า) — เข้าสำเร็จแล้วเบราว์เซอร์จำ token ที่ลงลายมือชื่อไว้
/// เปลี่ยนรหัสผ่านเมื่อไร token เดิมของทุกเครื่องใช้ไม่ได้ทันที (ต้องใส่ใหม่)
/// </summary>
public sealed class ViewerAuth
{
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromDays(365);
    private readonly SettingsStore _settings;
    private readonly Func<DateTime> _now;
    private readonly byte[] _key;
    private readonly LoginThrottle _throttle;

    public ViewerAuth(SettingsStore settings, string configDir, Func<DateTime> now)
    {
        _settings = settings;
        _now = now;
        _throttle = new LoginThrottle(now);
        var keyFile = Path.Combine(configDir, "secret.key");
        if (File.Exists(keyFile))
        {
            _key = File.ReadAllBytes(keyFile);
        }
        else
        {
            _key = RandomNumberGenerator.GetBytes(32);
            Directory.CreateDirectory(configDir);
            File.WriteAllBytes(keyFile, _key);
        }
    }

    public (LoginResult Result, string? Token) Login(string? user, string? password, string ip)
    {
        var s = _settings.Load();
        if (!s.HasViewerAccount) return (LoginResult.NotConfigured, null);
        if (_throttle.IsLocked(ip)) return (LoginResult.LockedOut, null);
        var userOk = string.Equals((user ?? "").Trim(), s.ViewerUser, StringComparison.OrdinalIgnoreCase);
        var passOk = PasswordHasher.Verify(password ?? "", s.ViewerPasswordHash!, s.ViewerPasswordSalt!);
        if (!userOk || !passOk)
        {
            _throttle.Fail(ip);
            return (LoginResult.Wrong, null);
        }
        _throttle.Succeed(ip);
        return (LoginResult.Ok, CreateToken(s.ViewerUser!, s.CredentialVersion));
    }

    /// <returns>ชื่อผู้ใช้ ถ้า token ยังใช้ได้</returns>
    public string? Validate(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 300) return null;
        var parts = token.Split('.');
        if (parts.Length != 4 || !int.TryParse(parts[1], out var version) || !long.TryParse(parts[2], out var issued)) return null;
        var expected = Sign($"{parts[0]}.{parts[1]}.{parts[2]}");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[3]))) return null;
        if (_now() - DateTimeOffset.FromUnixTimeSeconds(issued).UtcDateTime > TokenLifetime) return null;
        var s = _settings.Load();
        string user;
        try
        {
            user = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0]));
        }
        catch (FormatException)
        {
            return null;
        }
        return s.HasViewerAccount && version == s.CredentialVersion && string.Equals(user, s.ViewerUser, StringComparison.OrdinalIgnoreCase)
            ? user
            : null;
    }

    private string CreateToken(string user, int version)
    {
        var body = $"{Convert.ToBase64String(Encoding.UTF8.GetBytes(user))}.{version}.{new DateTimeOffset(_now()).ToUnixTimeSeconds()}";
        return body + "." + Sign(body);
    }

    private string Sign(string body) => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(body)));
}
