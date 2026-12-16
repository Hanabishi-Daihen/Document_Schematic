using System.Collections.ObjectModel;
using System.Windows.Input;

namespace ControlDrawings.Core.ViewModels;

/// <summary>หน้าตั้งค่าเครื่อง (สำหรับผู้เขียนโปรแกรม): ใส่บัญชี QNAP → ทดสอบ → บันทึก</summary>
public sealed class SetupViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly SetupService _service;
    private readonly AppSettings _settings;
    private string _userName = "";
    private string _password = "";
    private string _authorEmail;
    private bool _cleanOldConnections = true;
    private bool _hasTested;
    private bool _isBusy;
    private string _cleanupSummary = "";

    public SetupViewModel(MainViewModel main, SetupService service, AppSettings settings)
    {
        _main = main;
        _service = service;
        _settings = settings;
        _authorEmail = settings.AuthorEmail;
        SharePath = settings.Location.DocumentsRoot;
        TestCommand = new AsyncCommand(TestAsync, () => !IsBusy && CanTest);
        SaveCommand = new AsyncCommand(SaveAsync, () => !IsBusy && CanSave);
        CancelCommand = new AsyncCommand(main.CancelSetupAsync, () => !IsBusy);
    }

    public string SharePath { get; }

    public string UserName
    {
        get => _userName;
        set { if (Set(ref _userName, value)) InputsChanged(); }
    }

    /// <summary>PasswordBox ผูกค่าโดยตรงไม่ได้ — หน้าจอส่งค่ามาจาก code-behind</summary>
    public string Password
    {
        get => _password;
        set { if (Set(ref _password, value)) InputsChanged(); }
    }

    public string AuthorEmail
    {
        get => _authorEmail;
        set { if (Set(ref _authorEmail, value)) Refresh(); }
    }

    public bool CleanOldConnections
    {
        get => _cleanOldConnections;
        set => Set(ref _cleanOldConnections, value);
    }

    public ObservableCollection<CheckResult> Checks { get; } = [];

    public bool HasTested { get => _hasTested; private set => Set(ref _hasTested, value); }

    public bool IsBusy
    {
        get => _isBusy;
        private set { if (Set(ref _isBusy, value)) Refresh(); }
    }

    public string CleanupSummary { get => _cleanupSummary; private set => Set(ref _cleanupSummary, value); }

    public bool CanTest => UserName.Trim().Length > 0 && Password.Length > 0;

    public bool CanSave => HasTested && SetupService.CanSave(Checks) && IsValidEmail(AuthorEmail);

    public bool HasWarning => Checks.Any(c => c.Status == CheckStatus.Warning);

    public ICommand TestCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    private ShareCredential Credential => new(UserName.Trim(), Password);

    public async Task TestAsync()
    {
        IsBusy = true;
        Checks.Clear();
        HasTested = false;
        try
        {
            if (CleanOldConnections)
            {
                var removed = await Task.Run(() => _service.CleanExistingConnections(_settings.Location));
                CleanupSummary = removed.Count == 0
                    ? "ไม่พบรหัสหรือ drive เดิมของ Windows ที่ชี้ไปเซิร์ฟเวอร์นี้"
                    : "ลบออกแล้ว: " + string.Join(", ", removed);
            }
            foreach (var check in await _service.TestAsync(Credential, _settings.Location))
                Checks.Add(check);
            HasTested = true;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasWarning));
        }
    }

    public async Task SaveAsync()
    {
        if (!CanSave) return;
        IsBusy = true;
        try
        {
            _service.Save(Credential);
            await _main.CompleteSetupAsync(_settings with { AuthorEmail = AuthorEmail.Trim() });
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void InputsChanged()
    {
        // เปลี่ยนบัญชีแล้วต้องทดสอบใหม่ก่อนบันทึก
        if (HasTested)
        {
            HasTested = false;
            Checks.Clear();
            OnPropertyChanged(nameof(HasWarning));
        }
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(CanTest));
        OnPropertyChanged(nameof(CanSave));
        ((AsyncCommand)TestCommand).RaiseCanExecuteChanged();
        ((AsyncCommand)SaveCommand).RaiseCanExecuteChanged();
        ((AsyncCommand)CancelCommand).RaiseCanExecuteChanged();
    }

    public static bool IsValidEmail(string value)
    {
        var v = value.Trim();
        var at = v.IndexOf('@');
        return at > 0 && at == v.LastIndexOf('@') && v.IndexOf('.', at) > at + 1 && !v.EndsWith('.') && !v.Contains(' ');
    }
}
