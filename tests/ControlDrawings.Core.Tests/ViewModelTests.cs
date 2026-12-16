using ControlDrawings.Core;
using ControlDrawings.Core.ViewModels;
using Xunit;

namespace ControlDrawings.Core.Tests;

public class ViewModelTests
{
    private static async Task<MainViewModel> StartedApp(TestEnv env)
    {
        var main = new MainViewModel(env.Services());
        await main.StartAsync();
        return main;
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    [Fact]
    public async Task Machine_without_login_shows_contact_screen_and_mail_button()
    {
        using var env = new TestEnv();

        var main = await StartedApp(env);

        Assert.Equal(Screen.Status, main.Screen);
        var status = main.Status!;
        Assert.True(status.IsNotLoggedIn);
        Assert.Equal("ยังไม่ได้ Login เข้าระบบ", status.Title);
        Assert.Contains("ติดต่อผู้เขียนโปรแกรม", status.Message);
        Assert.Equal("PC-ENG-014", status.MachineName);
        Assert.Equal("premwit@daihen.co.th", status.AuthorEmail);
        Assert.False(main.GoHomeCommand.CanExecute(null));

        status.ContactCommand.Execute(null);
        Assert.StartsWith("mailto:premwit@daihen.co.th", env.Ui.Uris.Single().AbsoluteUri);
    }

    [Fact]
    public async Task Changed_password_shows_logon_failed_screen()
    {
        using var env = new TestEnv();
        env.Credentials.Stored = new ShareCredential("user", "old");

        var main = await StartedApp(env);

        Assert.Equal(StartupState.LogonFailed, main.Status!.State);
        Assert.Contains("ติดต่อผู้เขียนโปรแกรม", main.Status.Message);
    }

    [Fact]
    public async Task Author_sets_up_machine_then_home_shows_series()
    {
        using var env = new TestEnv();
        env.AddFile("EDPxxx Projects/EDP0009/a.pdf");
        env.AddFile("EDPxxx Projects/EDP0010/a.pdf");
        env.AddFile("PPxxxxx Projects/PP00231/a.pdf");
        env.Cleaner.Result = ["drive Z: (\\\\192.168.0.26\\control-ds)"];
        var main = await StartedApp(env);

        main.OpenSetupCommand.Execute(null);
        var setup = main.Setup!;
        Assert.Equal(Screen.Setup, main.Screen);
        Assert.False(setup.TestCommand.CanExecute(null));

        setup.UserName = "user";
        setup.Password = "right";
        await setup.TestAsync();

        Assert.Equal([env.Location.Host], env.Cleaner.Hosts);
        Assert.Contains("drive Z:", setup.CleanupSummary);
        Assert.True(setup.CanSave);

        await setup.SaveAsync();

        Assert.Equal(new ShareCredential("user", "right"), env.Credentials.Stored);
        Assert.Equal(Screen.Home, main.Screen);
        Assert.True(main.IsConnected);
        Assert.Equal(["EDP", "PP"], main.Home!.Series.Select(s => s.Code));
        await Until(() => main.Home.Series.All(s => s.ProjectCount is not null));
        Assert.Equal([2, 1], main.Home.Series.Select(s => s.ProjectCount!.Value));
        Assert.Equal("บันทึกการตั้งค่าเครื่องนี้แล้ว", main.Toast);
    }

    [Fact]
    public async Task Setup_needs_retest_after_password_change_and_valid_email()
    {
        using var env = new TestEnv();
        var main = await StartedApp(env);
        main.OpenSetup();
        var setup = main.Setup!;
        setup.UserName = "user";
        setup.Password = "right";
        await setup.TestAsync();
        Assert.True(setup.CanSave);

        setup.Password = "right2";
        Assert.False(setup.CanSave);
        Assert.Empty(setup.Checks);

        setup.Password = "right";
        await setup.TestAsync();
        setup.AuthorEmail = "not an email";
        Assert.False(setup.CanSave);
        setup.AuthorEmail = "premwit@daihen.co.th";
        Assert.True(setup.CanSave);
    }

    [Fact]
    public async Task Setup_saves_author_email_to_machine_settings()
    {
        using var env = new TestEnv();
        var main = await StartedApp(env);
        main.OpenSetup();
        main.Setup!.UserName = "user";
        main.Setup.Password = "right";
        main.Setup.AuthorEmail = "drawings@daihen.co.th";
        await main.Setup.TestAsync();
        await main.Setup.SaveAsync();

        Assert.Equal("drawings@daihen.co.th", new SettingsStore(env.Paths).Load().AuthorEmail);
    }

    [Fact]
    public async Task Browse_breadcrumbs_filter_and_root_guard()
    {
        using var env = new TestEnv();
        env.Credentials.Stored = new ShareCredential("user", "right");
        env.AddFile("EDPxxx Projects/EDP0009/EDP0009 SLD Rev.B.pdf");
        env.AddFile("EDPxxx Projects/EDP0009/EDP0009 IO List.xlsx");
        var main = await StartedApp(env);

        await main.Home!.OpenSeriesCommand.ExecuteAsyncFor(main.Home.Series[0]);
        var browser = main.Browser!;
        Assert.Equal(Screen.Browser, main.Screen);
        await browser.OpenItemAsync(browser.Items.Single());

        Assert.Equal(["3 CONTROL DRAWINGS", "EDPxxx Projects", "EDP0009"], browser.Breadcrumbs.Select(c => c.Name));
        Assert.Equal("0 โฟลเดอร์ · 2 ไฟล์", browser.Summary);
        browser.Filter = "io list";
        Assert.Equal(["EDP0009 IO List.xlsx"], browser.Items.Select(i => i.Name));

        await browser.NavigateAsync(env.ShareRoot);
        Assert.Equal(env.Location.DocumentsRoot, browser.CurrentPath);
        Assert.False(browser.CanGoUp);
    }

    [Fact]
    public async Task Selecting_pdf_previews_local_read_only_copy_and_records_recent()
    {
        using var env = new TestEnv();
        env.Credentials.Stored = new ShareCredential("user", "right");
        env.AddFile("EDPxxx Projects/EDP0009/sld.pdf", "%PDF");
        env.AddFile("EDPxxx Projects/EDP0009/layout.dwg", "dwg");
        var main = await StartedApp(env);
        var browser = main.Browser!;
        await browser.NavigateAsync(env.Docs("EDPxxx Projects", "EDP0009"));

        browser.Selected = browser.Items.Single(i => i.Name == "sld.pdf");
        await Until(() => browser.PreviewState == PreviewState.Ready);

        Assert.Equal("%PDF", File.ReadAllText(browser.PreviewPath!));
        Assert.StartsWith(env.Paths.CacheDir, browser.PreviewPath);
        Assert.True(File.GetAttributes(browser.PreviewPath!).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal("sld.pdf", new RecentFilesStore(env.Paths).Load().Single().Name);

        browser.Selected = browser.Items.Single(i => i.Name == "layout.dwg");
        Assert.Equal(PreviewState.NotSupported, browser.PreviewState);
        await ((AsyncCommand)browser.OpenExternalCommand).ExecuteAsync();
        Assert.EndsWith("layout.dwg", env.Ui.Opened.Single());

        main.Home!.ReloadRecent();
        await main.Home.OpenRecentCommand.ExecuteAsyncFor(main.Home.Recent.First(r => r.Name == "sld.pdf"));
        Assert.Equal("sld.pdf", browser.Selected?.Name);
    }

    [Fact]
    public async Task Download_file_and_whole_folder()
    {
        using var env = new TestEnv();
        env.Credentials.Stored = new ShareCredential("user", "right");
        env.AddFile("EDPxxx Projects/EDP0009/a.pdf", "A");
        env.AddFile("EDPxxx Projects/EDP0009/sub/b.pdf", "B");
        var main = await StartedApp(env);
        var browser = main.Browser!;
        await browser.NavigateAsync(env.Docs("EDPxxx Projects", "EDP0009"));

        env.Ui.SaveFileAnswer = Path.Combine(env.Downloads, "copy.pdf");
        await browser.DownloadAsync(browser.Items.Single(i => i.Name == "a.pdf"));
        Assert.Equal("A", File.ReadAllText(env.Ui.SaveFileAnswer));
        Assert.Contains("ดาวน์โหลดแล้ว", main.Toast);

        Directory.CreateDirectory(Path.Combine(env.Downloads, "EDP0009"));
        env.Ui.FolderAnswer = env.Downloads;
        await browser.DownloadFolderAsync(null);
        var target = Path.Combine(env.Downloads, "EDP0009 (1)");
        Assert.Equal("A", File.ReadAllText(Path.Combine(target, "a.pdf")));
        Assert.Equal("B", File.ReadAllText(Path.Combine(target, "sub", "b.pdf")));
        Assert.Contains("ดาวน์โหลด 2 ไฟล์แล้ว", main.Toast);
        Assert.False(browser.IsTransferring);

        env.Ui.SaveFileAnswer = null;
        await browser.DownloadAsync(browser.Items.Single(i => i.Name == "a.pdf"));
        Assert.Empty(env.Ui.Messages);
    }

    [Fact]
    public async Task Server_lost_while_browsing_shows_error_in_place()
    {
        using var env = new TestEnv();
        env.Credentials.Stored = new ShareCredential("user", "right");
        var main = await StartedApp(env);

        await main.Browser!.NavigateAsync(env.Docs("gone"));

        Assert.Contains("ไม่พบโฟลเดอร์", main.Browser.Error);
        Assert.False(main.Browser.IsEmpty);
    }
}

internal static class CommandExtensions
{
    public static Task ExecuteAsyncFor(this System.Windows.Input.ICommand command, object parameter) =>
        ((AsyncCommand)command).ExecuteAsync(parameter);
}
