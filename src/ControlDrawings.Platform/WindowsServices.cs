using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ControlDrawings.Core;
using Microsoft.Win32.SafeHandles;

namespace ControlDrawings.Platform;

/// <summary>
/// เชื่อมต่อ QNAP ด้วยบัญชีเฉพาะโปรแกรม: LogonUser(NEW_CREDENTIALS) + impersonation
/// การเชื่อมต่อ SMB ที่เกิดขึ้นเป็นของ logon session ใหม่นี้เท่านั้น Explorer ของผู้ใช้จึงนำไปใช้ต่อไม่ได้
/// และไม่มีการ map drive หรือบันทึกรหัสลง Windows
/// </summary>
public sealed class ImpersonationContextFactory : INetworkContextFactory
{
    public INetworkContext Create(ShareCredential credential, ShareLocation location)
    {
        var (domain, user) = credential.Split(location.Host);
        if (!NativeMethods.LogonUser(user, domain, credential.Password,
                NativeMethods.LOGON32_LOGON_NEW_CREDENTIALS, NativeMethods.LOGON32_PROVIDER_WINNT50, out var token))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            throw ShareErrors.Classify(error);
        }
        return new ImpersonationContext(token);
    }

    private sealed class ImpersonationContext(SafeAccessTokenHandle token) : INetworkContext
    {
        public T Run<T>(Func<T> action) => WindowsIdentity.RunImpersonated(token, action);

        public void Dispose() => token.Dispose();
    }
}

/// <summary>
/// เก็บบัญชี QNAP ใน C:\ProgramData\ControlDrawings\credential.dat เข้ารหัสด้วย DPAPI ระดับเครื่อง
/// ("Login" เป็นของเครื่อง: ทุกบัญชี Windows ในเครื่องนี้ใช้ได้ แต่คัดลอกไฟล์ไปเครื่องอื่นแล้วถอดรหัสไม่ได้)
/// </summary>
public sealed class DpapiCredentialStore(AppPaths paths) : ICredentialStore
{
    // ทำให้ข้อมูลที่เข้ารหัสใช้ได้เฉพาะโปรแกรมนี้ (โปรแกรมอื่นที่เรียก DPAPI ระดับเครื่องตรงๆ ถอดไม่ได้)
    private static readonly byte[] Entropy = "ControlDrawings/credential/v1"u8.ToArray();

    private sealed record Payload(string UserName, string Password);

    public ShareCredential? Load()
    {
        try
        {
            if (!File.Exists(paths.CredentialFile)) return null;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(paths.CredentialFile), Entropy,
                DataProtectionScope.LocalMachine);
            var payload = JsonSerializer.Deserialize<Payload>(plain);
            return payload is null || payload.UserName.Length == 0 ? null : new ShareCredential(payload.UserName, payload.Password);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or JsonException or UnauthorizedAccessException)
        {
            // ไฟล์เสียหรือมาจากเครื่องอื่น = ยังไม่ได้ Login
            return null;
        }
    }

    public void Save(ShareCredential credential)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(new Payload(credential.UserName, credential.Password));
        try
        {
            var protectedBytes = ProtectedData.Protect(plain, Entropy, DataProtectionScope.LocalMachine);
            Directory.CreateDirectory(paths.MachineDataDir);
            var temp = paths.CredentialFile + ".tmp";
            File.WriteAllBytes(temp, protectedBytes);
            LocalFiles.ReplaceWith(temp, paths.CredentialFile);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public void Delete()
    {
        if (File.Exists(paths.CredentialFile)) File.Delete(paths.CredentialFile);
    }
}

/// <summary>ลบรหัสที่ Windows จำไว้ และ drive ที่ map ไปเซิร์ฟเวอร์ — ทำผ่าน API ไม่ใช้ net use / cmdkey</summary>
public sealed class WindowsConnectionCleaner : IWindowsConnectionCleaner
{
    public IReadOnlyList<string> RemoveSavedConnections(string host)
    {
        var removed = new List<string>();

        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            var local = $"{letter}:";
            var remote = new StringBuilder(512);
            var length = remote.Capacity;
            if (NativeMethods.WNetGetConnection(local, remote, ref length) != NativeMethods.NO_ERROR) continue;
            if (!CredentialTargets.IsUncOnHost(remote.ToString(), host)) continue;
            if (NativeMethods.WNetCancelConnection2(local, NativeMethods.CONNECT_UPDATE_PROFILE, true) == NativeMethods.NO_ERROR)
                removed.Add($"drive {local} ({remote})");
        }

        // การเชื่อมต่อแบบไม่มี drive letter ที่ค้างอยู่ (ไม่สนใจผล — ไม่มีก็ไม่เป็นไร)
        NativeMethods.WNetCancelConnection2($@"\\{host}\IPC$", 0, true);

        if (NativeMethods.CredEnumerate(null, 0, out var count, out var buffer))
        {
            var targets = new List<(string Target, uint Type)>();
            try
            {
                for (var i = 0; i < count; i++)
                {
                    var ptr = Marshal.ReadIntPtr(buffer, i * IntPtr.Size);
                    var cred = Marshal.PtrToStructure<NativeMethods.CREDENTIAL>(ptr);
                    var target = Marshal.PtrToStringUni(cred.TargetName) ?? "";
                    if (CredentialTargets.MatchesHost(target, host)) targets.Add((target, cred.Type));
                }
            }
            finally
            {
                NativeMethods.CredFree(buffer);
            }
            foreach (var (target, type) in targets)
                if (NativeMethods.CredDelete(target, type, 0))
                    removed.Add($"รหัสที่บันทึกไว้ ({target})");
        }

        return removed;
    }
}

/// <summary>ลองเปิดโฟลเดอร์ด้วยสิทธิ์ของผู้ใช้ Windows เอง (นอกโปรแกรม) — ถ้าเปิดได้แปลว่า Explorer ก็เปิดได้</summary>
public sealed class OutsideAccessProbe : IOutsideAccessProbe
{
    public bool CanOpenWithoutApp(string path)
    {
        try
        {
            return Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

public sealed class WindowsSystemInfo : ISystemInfo
{
    public MachineInfo Machine { get; } = new(Environment.MachineName, Environment.UserName);
}
