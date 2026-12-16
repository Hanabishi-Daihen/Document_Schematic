using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ControlDrawings.Core;
using ControlDrawings.Core.ViewModels;
using Microsoft.Web.WebView2.Core;

namespace ControlDrawings.App.Views;

public partial class BrowserView : UserControl
{
    private BrowserViewModel? _vm;
    private Task<bool>? _webViewReady;

    public BrowserView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = DataContext as BrowserViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnViewModelChanged;
        _ = ShowPreviewAsync();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BrowserViewModel.PreviewPath) or nameof(BrowserViewModel.PreviewState))
            _ = ShowPreviewAsync();
    }

    /// <summary>แสดง PDF/รูปจากสำเนาในเครื่องด้วย WebView2 (ตัวอ่าน PDF ของ Edge) — ไม่โหลดอะไรจากอินเทอร์เน็ต</summary>
    private async Task ShowPreviewAsync()
    {
        var path = _vm?.PreviewState == PreviewState.Ready ? _vm.PreviewPath : null;
        if (path is null)
        {
            Preview.Visibility = Visibility.Collapsed;
            PreviewMessagePanel.Visibility = Visibility.Visible;
            return;
        }

        if (!await EnsureWebViewAsync())
        {
            Preview.Visibility = Visibility.Collapsed;
            PreviewMessagePanel.Visibility = Visibility.Visible;
            PreviewMessage.Text = "เครื่องนี้ยังไม่มี Microsoft Edge WebView2 จึงดูตัวอย่างในโปรแกรมไม่ได้ — กด \"เปิดด้วยโปรแกรมในเครื่อง\" แทน";
            return;
        }
        if (_vm?.PreviewPath != path) return; // ผู้ใช้เลือกไฟล์อื่นแล้ว

        Preview.CoreWebView2.Navigate(new Uri(path).AbsoluteUri);
        PreviewMessagePanel.Visibility = Visibility.Collapsed;
        Preview.Visibility = Visibility.Visible;
    }

    private Task<bool> EnsureWebViewAsync() => _webViewReady ??= InitWebViewAsync();

    private async Task<bool> InitWebViewAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, AppPaths.ForCurrentUser().WebViewDataDir);
            await Preview.EnsureCoreWebView2Async(env);
            var settings = Preview.CoreWebView2.Settings;
            settings.AreDevToolsEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = true;
            // แสดงได้เฉพาะไฟล์ในเครื่อง ลิงก์ในเอกสารเปิดด้วยเบราว์เซอร์ของ Windows แทน
            Preview.CoreWebView2.NavigationStarting += (_, args) =>
            {
                if (args.Uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return;
                args.Cancel = true;
                OpenExternally(args.Uri);
            };
            Preview.CoreWebView2.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                OpenExternally(args.Uri);
            };
            return true;
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void OpenExternally(string uri)
    {
        if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
    }

    private void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FileList.SelectedItem is FsItem item && _vm is not null) OpenItem(item);
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        if (e.Key == Key.Enter && FileList.SelectedItem is FsItem item)
        {
            OpenItem(item);
            e.Handled = true;
        }
        else if (e.Key == Key.Back)
        {
            _vm.UpCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OpenItem(FsItem item)
    {
        if (item.IsFolder) _vm!.OpenItemCommand.Execute(item);
        else _vm!.OpenExternalCommand.Execute(null);
    }
}
