using System.Windows.Input;

namespace ControlDrawings.Core.ViewModels;

/// <summary>หน้าจอเต็มที่แสดงเมื่อใช้งานไม่ได้: ยังไม่ได้ Login / รหัสผิด / ติดต่อเซิร์ฟเวอร์ไม่ได้</summary>
public sealed class StatusViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public StatusViewModel(MainViewModel main, StartupState state, string detail)
    {
        _main = main;
        State = state;
        var machine = main.Services.System.Machine;
        MachineName = machine.MachineName;
        UserName = machine.UserName;
        AuthorEmail = main.Settings.AuthorEmail;

        (Title, Message) = state switch
        {
            StartupState.NotLoggedIn => ("ยังไม่ได้ Login เข้าระบบ",
                "เครื่องนี้ยังไม่เคยตั้งค่าการเข้าใช้โฟลเดอร์กลาง กรุณาติดต่อผู้เขียนโปรแกรม เพื่อเข้ามาตั้งค่าให้ครั้งเดียว หลังจากนั้นเปิดโปรแกรมใช้งานได้ทันทีทุกครั้ง"),
            StartupState.LogonFailed => ("รหัสผ่านของระบบใช้ไม่ได้",
                "รหัสผ่านที่บันทึกในเครื่องนี้ใช้เข้าโฟลเดอร์กลางไม่ได้แล้ว (อาจถูกเปลี่ยน) กรุณาติดต่อผู้เขียนโปรแกรม"),
            StartupState.Unreachable => ("ติดต่อโฟลเดอร์กลางไม่ได้",
                "ตรวจว่าเครื่องต่อสาย LAN หรือ Wi-Fi ของบริษัทอยู่ แล้วกด \"ลองเชื่อมต่ออีกครั้ง\" — ถ้ายังไม่ได้ ให้ติดต่อผู้เขียนโปรแกรม"),
            _ => ("เปิดโฟลเดอร์กลางไม่ได้", detail + " — กรุณาติดต่อผู้เขียนโปรแกรม"),
        };
        Reason = state == StartupState.NotLoggedIn ? "ไม่พบรหัสผ่านที่บันทึกไว้" : detail;

        ContactCommand = new RelayCommand(Contact);
        RetryCommand = new AsyncCommand(main.StartAsync);
        SetupCommand = new RelayCommand(main.OpenSetup);
    }

    public StartupState State { get; }
    public string Title { get; }
    public string Message { get; }
    public string Reason { get; }
    public string MachineName { get; }
    public string UserName { get; }
    public string AuthorEmail { get; }
    public bool IsNotLoggedIn => State == StartupState.NotLoggedIn;

    public ICommand ContactCommand { get; }
    public ICommand RetryCommand { get; }
    public ICommand SetupCommand { get; }

    private void Contact()
    {
        var draft = MailDraft.NotLoggedIn(AuthorEmail, _main.Services.System.Machine);
        if (State != StartupState.NotLoggedIn)
            draft = draft with
            {
                Subject = $"[Control Drawings] เครื่อง {MachineName} เข้าโฟลเดอร์กลางไม่ได้",
                Body = draft.Body.Replace("ยังไม่ได้ Login เข้าระบบ Control Drawings รบกวนตั้งค่าให้ด้วยครับ/ค่ะ",
                    $"เปิดโปรแกรม Control Drawings แล้วขึ้นว่า \"{Title}\" ({Reason})"),
            };
        try
        {
            _main.Services.Ui.OpenUri(draft.ToMailtoUri());
        }
        catch (Exception)
        {
            _main.Services.Ui.ShowMessage($"เปิดโปรแกรมอีเมลไม่ได้ กรุณาส่งอีเมลถึง {AuthorEmail}\nชื่อเครื่อง: {MachineName}");
        }
    }
}
