namespace ControlDrawings.Core;

/// <summary>แปลง exception ของการเข้าถึง SMB เป็นสาเหตุที่แสดงผู้ใช้ได้</summary>
public static class ShareErrors
{
    // Win32 error codes (อยู่ใน 16 bit ล่างของ HResult)
    private const int AccessDenied = 5;
    private const int BadNetPath = 53;
    private const int NetNameDeleted = 64;
    private const int BadNetName = 67;
    private const int SemTimeout = 121;
    private const int SessionCredentialConflict = 1219;
    private const int NetworkUnreachable = 1231;
    private const int HostUnreachable = 1232;
    private const int LogonFailure = 1326;
    private const int AccountRestriction = 1327;
    private const int PasswordExpired = 1330;
    private const int AccountDisabled = 1331;
    private const int AccountLockedOut = 1909;

    public static ShareException Classify(Exception ex)
    {
        if (ex is ShareException se) return se;
        var code = ex.HResult & 0xFFFF;
        var kind = code switch
        {
            LogonFailure or AccountRestriction or PasswordExpired or AccountDisabled or AccountLockedOut
                => ShareErrorKind.LogonFailed,
            SessionCredentialConflict => ShareErrorKind.CredentialConflict,
            BadNetPath or NetNameDeleted or SemTimeout or NetworkUnreachable or HostUnreachable
                => ShareErrorKind.Unreachable,
            BadNetName => ShareErrorKind.NotFound,
            AccessDenied => ShareErrorKind.AccessDenied,
            _ => ex switch
            {
                UnauthorizedAccessException => ShareErrorKind.AccessDenied,
                DirectoryNotFoundException or FileNotFoundException => ShareErrorKind.NotFound,
                _ => ShareErrorKind.Unknown,
            },
        };
        return new ShareException(kind, Describe(kind), ex);
    }

    public static string Describe(ShareErrorKind kind) => kind switch
    {
        ShareErrorKind.Unreachable => "ติดต่อเซิร์ฟเวอร์โฟลเดอร์กลางไม่ได้ — ตรวจสาย LAN / Wi-Fi ของบริษัท",
        ShareErrorKind.LogonFailed => "ชื่อผู้ใช้หรือรหัสผ่านของระบบไม่ถูกต้อง (รหัสอาจถูกเปลี่ยน)",
        ShareErrorKind.AccessDenied => "บัญชีนี้ไม่มีสิทธิ์เปิดโฟลเดอร์นี้",
        ShareErrorKind.NotFound => "ไม่พบโฟลเดอร์หรือไฟล์ (อาจถูกย้ายหรือลบ)",
        ShareErrorKind.CredentialConflict =>
            "เครื่องนี้เชื่อมต่อเซิร์ฟเวอร์ด้วยบัญชีอื่นค้างอยู่ — ลองออกจากระบบ Windows แล้วเข้าใหม่",
        _ => "เกิดข้อผิดพลาดในการเชื่อมต่อโฟลเดอร์กลาง",
    };
}
