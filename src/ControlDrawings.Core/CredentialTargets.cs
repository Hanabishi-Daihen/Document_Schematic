namespace ControlDrawings.Core;

/// <summary>เทียบชื่อใน Windows Credential Manager / drive ที่ map กับเซิร์ฟเวอร์ของเรา</summary>
public static class CredentialTargets
{
    /// <summary>"192.168.0.26", "Domain:target=192.168.0.26", "*192.168.0.26", "\\192.168.0.26\share"</summary>
    public static bool MatchesHost(string target, string host)
    {
        var t = target;
        var eq = t.LastIndexOf('=');
        if (eq >= 0) t = t[(eq + 1)..];
        t = t.TrimStart('*', '\\');
        var end = t.IndexOfAny(['\\', '/']);
        if (end >= 0) t = t[..end];
        return t.Equals(host, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsUncOnHost(string unc, string host) =>
        unc.StartsWith($@"\\{host}\", StringComparison.OrdinalIgnoreCase) ||
        unc.Equals($@"\\{host}", StringComparison.OrdinalIgnoreCase);
}
