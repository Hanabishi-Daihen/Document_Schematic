using System.Windows;
using System.Windows.Threading;
using ControlDrawings.Core;
using ControlDrawings.Core.ViewModels;
using ControlDrawings.Platform;

namespace ControlDrawings.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        var paths = AppPaths.ForCurrentUser();
        var services = new AppServices(
            paths,
            new SettingsStore(paths),
            new DpapiCredentialStore(paths),
            new ImpersonationContextFactory(),
            new WindowsConnectionCleaner(),
            new OutsideAccessProbe(),
            new TcpHostProbe(),
            new WindowsSystemInfo(),
            new WpfUiServices(),
            () => DateTime.Now);

        var main = new MainViewModel(services);
        var window = new MainWindow { DataContext = main };
        MainWindow = window;
        window.Show();
        await main.StartAsync();
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show("เกิดข้อผิดพลาดที่ไม่คาดคิด:\n" + e.Exception.Message + "\n\nกรุณาแจ้งผู้เขียนโปรแกรม",
            "Control Drawings", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
