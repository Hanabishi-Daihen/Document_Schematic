namespace ControlDrawings.Core;

public enum StartupState { NotLoggedIn, Ready, LogonFailed, Unreachable, Error }

public sealed record StartupResult(StartupState State, IShareAccess? Share, string Message);

/// <summary>เชื่อมต่อด้วยบัญชีที่บันทึกในเครื่อง แล้วตัดสินว่าจะเปิดหน้าจอไหน</summary>
public sealed class ConnectionService(
    ICredentialStore credentials,
    INetworkContextFactory contexts)
{
    private INetworkContext? _current;

    public async Task<StartupResult> ConnectAsync(ShareLocation location, CancellationToken ct = default)
    {
        Disconnect();
        var credential = credentials.Load();
        if (credential is null)
            return new(StartupState.NotLoggedIn, null, "เครื่องนี้ยังไม่ได้ Login เข้าระบบ");

        try
        {
            _current = contexts.Create(credential, location);
            var share = new FileSystemShareAccess(_current);
            await share.ListAsync(location.DocumentsRoot, ct);
            return new(StartupState.Ready, share, "");
        }
        catch (ShareException ex)
        {
            Disconnect();
            var state = ex.Kind switch
            {
                ShareErrorKind.LogonFailed => StartupState.LogonFailed,
                ShareErrorKind.Unreachable => StartupState.Unreachable,
                _ => StartupState.Error,
            };
            return new(state, null, ex.Message);
        }
    }

    public void Disconnect()
    {
        _current?.Dispose();
        _current = null;
    }
}

/// <summary>
/// ขั้นตอนของหน้า "ตั้งค่าเครื่อง": ล้างการเชื่อมต่อเดิม → ทดสอบ 4 ข้อ → บันทึก
/// </summary>
public sealed class SetupService(
    ICredentialStore credentials,
    INetworkContextFactory contexts,
    IWindowsConnectionCleaner cleaner,
    IOutsideAccessProbe outsideProbe,
    IHostProbe hostProbe)
{
    public IReadOnlyList<string> CleanExistingConnections(ShareLocation location) =>
        cleaner.RemoveSavedConnections(location.Host);

    public async Task<IReadOnlyList<CheckResult>> TestAsync(ShareCredential credential, ShareLocation location,
        CancellationToken ct = default)
    {
        var results = new List<CheckResult>();

        if (!await hostProbe.CanReachAsync(location.Host, ct))
        {
            results.Add(new("เชื่อมต่อ QNAP " + location.Host, CheckStatus.Failed,
                "เครื่องนี้มองไม่เห็นเซิร์ฟเวอร์ — ตรวจสาย LAN / Wi-Fi ของบริษัท"));
            return results;
        }
        results.Add(new("เชื่อมต่อ QNAP " + location.Host, CheckStatus.Passed, "เครื่องนี้มองเห็นเซิร์ฟเวอร์ในวง LAN"));

        int seriesCount;
        using (var context = contexts.Create(credential, location))
        {
            try
            {
                var items = await new FileSystemShareAccess(context).ListAsync(location.DocumentsRoot, ct);
                seriesCount = items.Count(i => i.IsFolder);
            }
            catch (ShareException ex)
            {
                var credentialProblem = ex.Kind is ShareErrorKind.LogonFailed or ShareErrorKind.AccessDenied;
                results.Add(new("ชื่อผู้ใช้และรหัสผ่าน",
                    credentialProblem ? CheckStatus.Failed : CheckStatus.Passed,
                    credentialProblem ? ex.Message : "ใช้เฉพาะภายในโปรแกรม"));
                if (!credentialProblem)
                    results.Add(new("อ่านโฟลเดอร์ " + location.DocumentsFolder, CheckStatus.Failed, ex.Message));
                return results;
            }
        }
        results.Add(new("ชื่อผู้ใช้และรหัสผ่าน", CheckStatus.Passed, "ใช้เฉพาะภายในโปรแกรม"));
        results.Add(new("อ่านโฟลเดอร์ " + location.DocumentsFolder, CheckStatus.Passed, $"พบ {seriesCount} กลุ่มโปรเจกต์"));

        var outside = await Task.Run(() => outsideProbe.CanOpenWithoutApp(location.DocumentsRoot), ct);
        results.Add(outside
            ? new("Windows Explorer เข้าโฟลเดอร์ได้เองโดยไม่ผ่านโปรแกรม", CheckStatus.Warning,
                "ยังมีการเชื่อมต่อหรือรหัสเดิมค้างใน Windows — ให้ผู้ใช้ Sign out หรือ Restart เครื่อง แล้วทดสอบใหม่")
            : new("Windows Explorer เข้าโฟลเดอร์ด้วยรหัสนี้ไม่ได้", CheckStatus.Passed,
                "ไม่มีการ map drive และไม่บันทึกรหัสลง Windows"));
        return results;
    }

    public static bool CanSave(IReadOnlyList<CheckResult> results) =>
        results.Count >= 3 && results.All(r => r.Status != CheckStatus.Failed);

    public void Save(ShareCredential credential) => credentials.Save(credential);
}
