namespace ControlDrawings.Core;

/// <summary>บริบทเครือข่ายที่ใช้บัญชี QNAP เฉพาะโปรแกรม (Windows: impersonation แบบ NEW_CREDENTIALS)</summary>
public interface INetworkContext : IDisposable
{
    T Run<T>(Func<T> action);
}

public interface INetworkContextFactory
{
    INetworkContext Create(ShareCredential credential, ShareLocation location);
}

/// <summary>เก็บบัญชี QNAP แบบเข้ารหัสในเครื่อง ("Login" ของเครื่อง)</summary>
public interface ICredentialStore
{
    ShareCredential? Load();
    void Save(ShareCredential credential);
    void Delete();
}

/// <summary>ล้างรหัสผ่านที่ Windows จำไว้ และ drive ที่ map ไปยังเซิร์ฟเวอร์</summary>
public interface IWindowsConnectionCleaner
{
    /// <returns>รายการสิ่งที่ลบ (สำหรับแสดงผล)</returns>
    IReadOnlyList<string> RemoveSavedConnections(string host);
}

/// <summary>ตรวจว่า Windows ของเครื่องนี้ (นอกโปรแกรม เช่น Explorer) เปิดโฟลเดอร์กลางได้เองหรือไม่</summary>
public interface IOutsideAccessProbe
{
    bool CanOpenWithoutApp(string path);
}

public interface IHostProbe
{
    Task<bool> CanReachAsync(string host, CancellationToken ct);
}

public interface ISystemInfo
{
    MachineInfo Machine { get; }
}

/// <summary>สิ่งที่ต้องใช้หน้าต่าง/เชลล์ของ Windows — แยกออกมาให้ ViewModel ทดสอบได้</summary>
public interface IUiServices
{
    string? PickSaveFile(string suggestedName);
    string? PickFolder();
    void OpenWithDefaultApp(string localPath);
    void OpenUri(Uri uri);
    void ShowMessage(string message);
}
