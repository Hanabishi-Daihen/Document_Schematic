using ControlDrawings.Core;
using Xunit;

namespace ControlDrawings.Tests;

/// <summary>โฟลเดอร์ชั่วคราวแทนคลังแบบบน QNAP + โฟลเดอร์ config ของ container</summary>
public sealed class TempLibrary : IDisposable
{
    public TempLibrary()
    {
        Root = Path.Combine(Path.GetTempPath(), "cd-tests-" + Guid.NewGuid().ToString("N"));
        LibraryRoot = Path.Combine(Root, "3 CONTROL DRAWINGS");
        ConfigDir = Path.Combine(Root, "config");
        Directory.CreateDirectory(LibraryRoot);
    }

    public string Root { get; }
    public string LibraryRoot { get; }
    public string ConfigDir { get; }

    public string Add(string relative, string content = "x", DateTime? modified = null)
    {
        var path = Path.Combine([LibraryRoot, .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, modified ?? new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc));
        return path;
    }

    public Library Library() => new(LibraryRoot, "3 CONTROL DRAWINGS");

    public void Dispose() => Directory.Delete(Root, true);
}

public class LibraryTests
{
    [Fact]
    public void Lists_folders_first_in_natural_order_and_hides_system_items()
    {
        using var t = new TempLibrary();
        t.Add("EDPxxx Projects/EDP0010/a.pdf");
        t.Add("EDPxxx Projects/EDP0009/a.pdf");
        t.Add("EDPxxx Projects/Rev.10.pdf");
        t.Add("EDPxxx Projects/Rev.2.pdf");
        t.Add("EDPxxx Projects/Thumbs.db");
        t.Add("EDPxxx Projects/~$open.xlsx");
        t.Add("EDPxxx Projects/.ds-system/index.json");
        t.Add("EDPxxx Projects/@Recycle/old.pdf");

        var items = t.Library().List("EDPxxx Projects");

        Assert.Equal(["EDP0009", "EDP0010", "Rev.2.pdf", "Rev.10.pdf"], items.Select(i => i.Name));
        Assert.Equal("EDPxxx Projects/EDP0009", items[0].RelativePath);
        Assert.Equal(FileKind.Pdf, items[2].Kind);
        Assert.True(items[2].CanPreview);
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("EDPxxx Projects/../../secret.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("EDPxxx Projects/.ds-system/index.json")]
    [InlineData("EDPxxx Projects/@Recycle/old.pdf")]
    [InlineData("EDPxxx Projects//a.pdf")]
    public void Rejects_paths_outside_the_library_or_hidden(string path)
    {
        using var t = new TempLibrary();
        File.WriteAllText(Path.Combine(t.Root, "secret.txt"), "secret");
        t.Add("EDPxxx Projects/.ds-system/index.json");
        t.Add("EDPxxx Projects/@Recycle/old.pdf");
        t.Add("EDPxxx Projects/a.pdf");

        var ex = Assert.Throws<ShareException>(() => t.Library().GetFile(path));

        Assert.Equal(ShareErrorKind.NotFound, ex.Kind);
    }

    [Fact]
    public void Symbolic_links_are_hidden_so_they_cannot_point_outside()
    {
        using var t = new TempLibrary();
        t.Add("EDPxxx Projects/a.pdf");
        var outside = Path.Combine(t.Root, "outside");
        Directory.CreateDirectory(outside);
        Directory.CreateSymbolicLink(Path.Combine(t.LibraryRoot, "EDPxxx Projects", "link"), outside);

        Assert.Equal(["a.pdf"], t.Library().List("EDPxxx Projects").Select(i => i.Name));
    }

    [Fact]
    public void Series_have_codes_and_project_counts()
    {
        using var t = new TempLibrary();
        t.Add("EDPxxx Projects/EDP0009/a.pdf");
        t.Add("EDPxxx Projects/EDP0010/a.pdf");
        t.Add("PPxxxxx Projects/PP00231/a.pdf");
        t.Add("readme.txt");

        var series = t.Library().Series();

        Assert.Equal([("EDP", 2), ("PP", 1)], series.Select(s => (s.Code, s.ProjectCount)));
    }

    [Fact]
    public void Files_under_folder_include_subfolders()
    {
        using var t = new TempLibrary();
        t.Add("EDPxxx Projects/EDP0009/a.pdf");
        t.Add("EDPxxx Projects/EDP0009/sub/b.pdf");
        t.Add("EDPxxx Projects/EDP0010/c.pdf");

        var files = t.Library().FilesUnder("EDPxxx Projects/EDP0009");

        Assert.Equal(["EDPxxx Projects/EDP0009/a.pdf", "EDPxxx Projects/EDP0009/sub/b.pdf"], files.Select(f => f.Item.RelativePath).Order());
    }

    [Fact]
    public void Missing_library_is_reported()
    {
        var lib = new Library(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid()), "x");

        Assert.False(lib.IsAvailable);
        Assert.Throws<ShareException>(() => lib.List(""));
    }

    [Fact]
    public void Library_has_no_methods_that_write()
    {
        var names = typeof(Library).GetMethods().Select(m => m.Name).ToHashSet();

        Assert.DoesNotContain(names, n => n.Contains("Delete") || n.Contains("Write") || n.Contains("Move") || n.Contains("Upload") || n.Contains("Save"));
    }
}

public class NamingTests
{
    [Theory]
    [InlineData("EDPxxx Projects", "EDP")]
    [InlineData("MPxxxxx Projects", "MP")]
    [InlineData("SFxxxxx Projects", "SF")]
    [InlineData("Other folder", "Other folder")]
    public void Series_code_from_folder_name(string folder, string code) => Assert.Equal(code, Naming.SeriesCode(folder));

    [Theory]
    [InlineData(500, "500 B")]
    [InlineData(96 * 1024, "96 KB")]
    [InlineData(2_516_582, "2.4 MB")]
    public void Formats_sizes(long bytes, string text) => Assert.Equal(text, Naming.FormatSize(bytes));

    [Fact]
    public void Natural_comparer_orders_numbers_by_value() =>
        Assert.Equal(["Rev.1", "rev.2", "Rev.10"], new[] { "Rev.10", "rev.2", "Rev.1" }.Order(NaturalStringComparer.Instance));
}

public class DeviceAndAdminTests
{
    [Fact]
    public void Register_find_rename_and_revoke_devices_persist_hashed_tokens()
    {
        using var t = new TempLibrary();
        var now = new DateTime(2026, 12, 16, 2, 0, 0, DateTimeKind.Utc);
        var registry = new DeviceRegistry(t.ConfigDir, () => now);

        var (device, token) = registry.Register("  PC-ENG-014 สมชาย ", "10.0.0.5");

        Assert.Equal("PC-ENG-014 สมชาย", device.Name);
        Assert.DoesNotContain(token, File.ReadAllText(Path.Combine(t.ConfigDir, "devices.json")));
        var reloaded = new DeviceRegistry(t.ConfigDir, () => now.AddHours(1));
        Assert.Equal(device.Id, reloaded.FindByToken(token)?.Id);
        Assert.Equal(now.AddHours(1), reloaded.FindByToken(token)!.LastSeenUtc);
        Assert.Null(reloaded.FindByToken("wrong"));
        Assert.Null(reloaded.FindByToken(null));

        Assert.True(reloaded.Rename(device.Id, "PC-ENG-015"));
        Assert.True(reloaded.Revoke(device.Id));
        Assert.Null(new DeviceRegistry(t.ConfigDir, () => now).FindByToken(token));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Device_name_is_required(string name)
    {
        using var t = new TempLibrary();
        Assert.Throws<ArgumentException>(() => new DeviceRegistry(t.ConfigDir, () => DateTime.UtcNow).Register(name, "ip"));
    }

    [Fact]
    public void Admin_login_sessions_and_lockout()
    {
        var now = new DateTime(2026, 12, 16, 2, 0, 0, DateTimeKind.Utc);
        var auth = new AdminAuth("correct-horse", () => now);

        var (ok, session) = auth.Login("correct-horse", "1.1.1.1");
        Assert.Equal(AdminAuth.LoginResult.Ok, ok);
        Assert.True(auth.IsValid(session));

        for (var i = 0; i < 5; i++) Assert.Equal(AdminAuth.LoginResult.Wrong, auth.Login("nope", "2.2.2.2").Result);
        Assert.Equal(AdminAuth.LoginResult.LockedOut, auth.Login("correct-horse", "2.2.2.2").Result);
        Assert.Equal(AdminAuth.LoginResult.Ok, auth.Login("correct-horse", "3.3.3.3").Result);

        now = now.AddMinutes(11);
        Assert.Equal(AdminAuth.LoginResult.Ok, auth.Login("correct-horse", "2.2.2.2").Result);

        auth.Logout(session);
        Assert.False(auth.IsValid(session));
    }

    [Fact]
    public void Session_expires_and_short_password_is_not_configured()
    {
        var now = new DateTime(2026, 12, 16, 2, 0, 0, DateTimeKind.Utc);
        var auth = new AdminAuth("correct-horse", () => now);
        var session = auth.Login("correct-horse", "ip").Session;
        now = now.AddHours(9);
        Assert.False(auth.IsValid(session));

        Assert.Equal(AdminAuth.LoginResult.NotConfigured, new AdminAuth("short", () => now).Login("short", "ip").Result);
        Assert.Equal(AdminAuth.LoginResult.NotConfigured, new AdminAuth("", () => now).Login("", "ip").Result);
    }
}
