using System.Diagnostics;
using System.Windows;
using ControlDrawings.Core;
using Microsoft.Win32;

namespace ControlDrawings.App;

/// <summary>หน้าต่างเลือกไฟล์/โฟลเดอร์ และการเปิดไฟล์ด้วยโปรแกรมของ Windows (ShellExecute — ไม่ผ่าน CMD)</summary>
public sealed class WpfUiServices : IUiServices
{
    public string? PickSaveFile(string suggestedName)
    {
        var ext = System.IO.Path.GetExtension(suggestedName);
        var dialog = new SaveFileDialog
        {
            FileName = suggestedName,
            InitialDirectory = DownloadsFolder(),
            Filter = ext.Length > 0 ? $"{ext.TrimStart('.').ToUpperInvariant()} (*{ext})|*{ext}|ทุกไฟล์ (*.*)|*.*" : "ทุกไฟล์ (*.*)|*.*",
            OverwritePrompt = true,
        };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileName : null;
    }

    public string? PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = "เลือกโฟลเดอร์ที่จะเก็บไฟล์", InitialDirectory = DownloadsFolder() };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FolderName : null;
    }

    public void OpenWithDefaultApp(string localPath) =>
        Process.Start(new ProcessStartInfo(localPath) { UseShellExecute = true })?.Dispose();

    public void OpenUri(Uri uri) =>
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();

    public void ShowMessage(string message) =>
        MessageBox.Show(Application.Current.MainWindow!, message, "Control Drawings", MessageBoxButton.OK, MessageBoxImage.Information);

    private static string DownloadsFolder()
    {
        var downloads = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return System.IO.Directory.Exists(downloads) ? downloads : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }
}
