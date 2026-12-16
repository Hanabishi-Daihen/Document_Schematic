using System.Windows.Input;

namespace ControlDrawings.Core.ViewModels;

/// <summary>ทุกสิ่งที่ ViewModel ต้องใช้ — โปรแกรมจริงใส่ของ Windows, เทสต์ใส่ของปลอม</summary>
public sealed record AppServices(
    AppPaths Paths,
    SettingsStore Settings,
    ICredentialStore Credentials,
    INetworkContextFactory Contexts,
    IWindowsConnectionCleaner Cleaner,
    IOutsideAccessProbe OutsideProbe,
    IHostProbe HostProbe,
    ISystemInfo System,
    IUiServices Ui,
    Func<DateTime> Now);

public enum Screen { Loading, Status, Setup, Home, Browser }

public sealed class MainViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly ConnectionService _connection;
    private Screen _screen = Screen.Loading;
    private AppSettings _settings;
    private StatusViewModel? _status;
    private SetupViewModel? _setup;
    private HomeViewModel? _home;
    private BrowserViewModel? _browser;
    private string _toast = "";
    private bool _isConnected;
    private CancellationTokenSource? _toastTimer;

    public MainViewModel(AppServices services)
    {
        _services = services;
        _settings = services.Settings.Load();
        _connection = new ConnectionService(services.Credentials, services.Contexts);
        StartCommand = new AsyncCommand(StartAsync);
        OpenSetupCommand = new RelayCommand(OpenSetup);
        GoHomeCommand = new RelayCommand(() => Screen = Screen.Home, () => IsConnected);
        GoBrowserCommand = new RelayCommand(() =>
        {
            if (Browser is null) return;
            Screen = Screen.Browser;
            if (Browser.Breadcrumbs.Count == 0) _ = Browser.NavigateAsync(Browser.RootPath);
        }, () => IsConnected);
    }

    public AppServices Services => _services;
    public AppSettings Settings => _settings;

    public Screen Screen
    {
        get => _screen;
        set => Set(ref _screen, value);
    }

    public StatusViewModel? Status { get => _status; private set => Set(ref _status, value); }
    public SetupViewModel? Setup { get => _setup; private set => Set(ref _setup, value); }
    public HomeViewModel? Home { get => _home; private set => Set(ref _home, value); }
    public BrowserViewModel? Browser { get => _browser; private set => Set(ref _browser, value); }

    public bool IsConnected
    {
        get => _isConnected;
        private set
        {
            if (!Set(ref _isConnected, value)) return;
            ((RelayCommand)GoHomeCommand).RaiseCanExecuteChanged();
            ((RelayCommand)GoBrowserCommand).RaiseCanExecuteChanged();
        }
    }

    public string ShareDisplay => _settings.ShareRoot;

    public string Toast { get => _toast; private set => Set(ref _toast, value); }

    public ICommand StartCommand { get; }
    public ICommand OpenSetupCommand { get; }
    public ICommand GoHomeCommand { get; }
    public ICommand GoBrowserCommand { get; }

    public async Task StartAsync()
    {
        Screen = Screen.Loading;
        IsConnected = false;
        _settings = _services.Settings.Load();
        OnPropertyChanged(nameof(ShareDisplay));
        var result = await _connection.ConnectAsync(_settings.Location);
        if (result.State != StartupState.Ready || result.Share is null)
        {
            Status = new StatusViewModel(this, result.State, result.Message);
            Screen = Screen.Status;
            return;
        }

        IsConnected = true;
        var recent = new RecentFilesStore(_services.Paths);
        var cache = new PreviewCache(_services.Paths, result.Share);
        Browser = new BrowserViewModel(result.Share, cache, recent, _settings.Location, _services.Ui, _services.Now, ShowToast);
        Home = new HomeViewModel(result.Share, recent, _settings.Location, this);
        Screen = Screen.Home;
        await Home.LoadAsync();
    }

    public void OpenSetup()
    {
        Setup = new SetupViewModel(this,
            new SetupService(_services.Credentials, _services.Contexts, _services.Cleaner, _services.OutsideProbe,
                _services.HostProbe),
            _settings);
        Screen = Screen.Setup;
    }

    /// <summary>ออกจากหน้าตั้งค่าโดยไม่บันทึก</summary>
    public async Task CancelSetupAsync()
    {
        Setup = null;
        if (IsConnected) Screen = Screen.Home;
        else await StartAsync();
    }

    internal async Task CompleteSetupAsync(AppSettings settings)
    {
        _services.Settings.Save(settings);
        Setup = null;
        await StartAsync();
        ShowToast("บันทึกการตั้งค่าเครื่องนี้แล้ว");
    }

    public async Task OpenFolderAsync(string path, string? selectFullPath = null)
    {
        if (Browser is null) return;
        Screen = Screen.Browser;
        await Browser.NavigateAsync(path, selectFullPath);
    }

    public async void ShowToast(string message)
    {
        _toastTimer?.Cancel();
        var cts = _toastTimer = new CancellationTokenSource();
        Toast = message;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
            Toast = "";
        }
        catch (TaskCanceledException)
        {
            // มีข้อความใหม่มาแทน
        }
    }
}
