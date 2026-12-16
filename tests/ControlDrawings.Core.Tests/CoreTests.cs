using ControlDrawings.Core;
using Xunit;

namespace ControlDrawings.Core.Tests;

public class ShareAccessTests
{
    [Fact]
    public async Task Lists_folders_first_in_natural_order_and_hides_system_items()
    {
        using var env = new TestEnv();
        env.AddFile("EDPxxx Projects/EDP0010/a.pdf");
        env.AddFile("EDPxxx Projects/EDP0009/a.pdf");
        env.AddFile("EDPxxx Projects/EDP00010B/a.pdf");
        env.AddFile("EDPxxx Projects/Rev.10.pdf");
        env.AddFile("EDPxxx Projects/Rev.2.pdf");
        env.AddFile("EDPxxx Projects/Thumbs.db");
        env.AddFile("EDPxxx Projects/~$open.xlsx");
        env.AddFile("EDPxxx Projects/.ds-system/index.json");
        env.AddFile("EDPxxx Projects/@Recycle/old.pdf");

        var items = await new FileSystemShareAccess(new PassThroughContext()).ListAsync(env.Docs("EDPxxx Projects"));

        Assert.Equal(["EDP0009", "EDP0010", "EDP00010B", "Rev.2.pdf", "Rev.10.pdf"], items.Select(i => i.Name));
        Assert.True(items[0].IsFolder);
        Assert.Equal(FileKind.Pdf, items[3].Kind);
    }

    [Fact]
    public async Task Copy_keeps_modified_time_and_replaces_read_only_copy()
    {
        using var env = new TestEnv();
        var modified = new DateTime(2026, 11, 2, 8, 30, 0);
        var src = env.AddFile("a.pdf", "new content", modified);
        var dest = Path.Combine(env.Downloads, "a.pdf");
        File.WriteAllText(dest, "old");
        File.SetAttributes(dest, FileAttributes.ReadOnly);
        var reports = new List<double>();

        await new FileSystemShareAccess(new PassThroughContext())
            .CopyToLocalAsync(src, dest, new SyncProgress(reports.Add));

        Assert.Equal("new content", File.ReadAllText(dest));
        Assert.Equal(modified, File.GetLastWriteTime(dest));
        Assert.Equal(1, reports[^1]);
        Assert.False(File.Exists(dest + ".part"));
    }

    [Fact]
    public async Task Errors_inside_the_context_become_share_exceptions()
    {
        using var env = new TestEnv();
        var share = new FileSystemShareAccess(new PassThroughContext());

        var ex = await Assert.ThrowsAsync<ShareException>(() => share.ListAsync(env.Docs("missing")));

        Assert.Equal(ShareErrorKind.NotFound, ex.Kind);
    }

    [Fact]
    public void Share_access_has_no_methods_that_write_to_the_server()
    {
        var names = typeof(IShareAccess).GetMethods().Select(m => m.Name).ToList();

        Assert.Equal(["ListAsync", "CopyToLocalAsync"], names);
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}

public class ShareErrorsTests
{
    [Theory]
    [InlineData(1326, ShareErrorKind.LogonFailed)]
    [InlineData(1330, ShareErrorKind.LogonFailed)]
    [InlineData(53, ShareErrorKind.Unreachable)]
    [InlineData(1231, ShareErrorKind.Unreachable)]
    [InlineData(67, ShareErrorKind.NotFound)]
    [InlineData(1219, ShareErrorKind.CredentialConflict)]
    [InlineData(5, ShareErrorKind.AccessDenied)]
    public void Classifies_win32_codes(int code, ShareErrorKind expected)
    {
        var ex = new IOException("x", unchecked((int)0x80070000) | code);

        Assert.Equal(expected, ShareErrors.Classify(ex).Kind);
    }

    [Fact]
    public void Classifies_exception_types()
    {
        Assert.Equal(ShareErrorKind.AccessDenied, ShareErrors.Classify(new UnauthorizedAccessException()).Kind);
        Assert.Equal(ShareErrorKind.Unknown, ShareErrors.Classify(new InvalidOperationException()).Kind);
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
    public void Natural_comparer_orders_numbers_by_value()
    {
        var sorted = new[] { "Rev.10", "rev.2", "Rev.1" }.Order(NaturalStringComparer.Instance);

        Assert.Equal(["Rev.1", "rev.2", "Rev.10"], sorted);
    }

    [Fact]
    public void Mailto_keeps_address_and_encodes_thai_text()
    {
        var uri = MailDraft.NotLoggedIn("premwit@daihen.co.th", new MachineInfo("PC-1", "somchai")).ToMailtoUri();
        var text = uri.AbsoluteUri;

        Assert.StartsWith("mailto:premwit@daihen.co.th?subject=", text);
        Assert.Contains("PC-1", Uri.UnescapeDataString(text));
        Assert.Contains("%0D%0A", text);
        Assert.DoesNotContain(" ", text);
    }

    [Theory]
    [InlineData("192.168.0.26", true)]
    [InlineData("Domain:target=192.168.0.26", true)]
    [InlineData("*192.168.0.26", true)]
    [InlineData(@"\\192.168.0.26\control-ds", true)]
    [InlineData("192.168.0.260", false)]
    [InlineData("LegacyGeneric:target=other", false)]
    public void Credential_targets_match_only_our_host(string target, bool expected) =>
        Assert.Equal(expected, CredentialTargets.MatchesHost(target, "192.168.0.26"));

    [Fact]
    public void Credential_split_and_redaction()
    {
        var c = new ShareCredential(@"NAS01\user1", "secret");

        Assert.Equal(("NAS01", "user1"), c.Split("192.168.0.26"));
        Assert.Equal(("192.168.0.26", "user2"), new ShareCredential("user2", "x").Split("192.168.0.26"));
        Assert.DoesNotContain("secret", c.ToString());
    }

    [Fact]
    public void Share_location_host() => Assert.Equal("192.168.0.26", ShareLocation.Default.Host);
}

public class ConnectionTests
{
    [Fact]
    public async Task No_saved_credential_means_not_logged_in()
    {
        using var env = new TestEnv();

        var result = await new ConnectionService(env.Credentials, env.Contexts).ConnectAsync(env.Location);

        Assert.Equal(StartupState.NotLoggedIn, result.State);
        Assert.Equal(0, env.Contexts.Created);
    }

    [Theory]
    [InlineData("wrong", null, StartupState.LogonFailed)]
    [InlineData("right", ShareErrorKind.Unreachable, StartupState.Unreachable)]
    [InlineData("right", null, StartupState.Ready)]
    public async Task Startup_state_from_connection(string password, ShareErrorKind? fail, StartupState expected)
    {
        using var env = new TestEnv();
        env.Credentials.Stored = new ShareCredential("user", password);
        env.Contexts.FailWith = fail;

        var result = await new ConnectionService(env.Credentials, env.Contexts).ConnectAsync(env.Location);

        Assert.Equal(expected, result.State);
        Assert.Equal(expected == StartupState.Ready, result.Share is not null);
        if (expected != StartupState.Ready) Assert.Equal(1, env.Contexts.Disposed);
    }

    private static SetupService Setup(TestEnv env) =>
        new(env.Credentials, env.Contexts, env.Cleaner, env.Outside, env.Host);

    [Fact]
    public async Task Setup_test_passes_all_four_checks()
    {
        using var env = new TestEnv();
        env.AddFile("EDPxxx Projects/x.pdf");
        env.AddFile("MPxxxxx Projects/x.pdf");

        var checks = await Setup(env).TestAsync(new ShareCredential("user", "right"), env.Location);

        Assert.Equal(4, checks.Count);
        Assert.All(checks, c => Assert.Equal(CheckStatus.Passed, c.Status));
        Assert.Contains("พบ 2 กลุ่มโปรเจกต์", checks[2].Detail);
        Assert.True(SetupService.CanSave(checks));
        Assert.Equal(1, env.Contexts.Disposed);
    }

    [Fact]
    public async Task Setup_test_stops_when_server_unreachable_or_password_wrong()
    {
        using var env = new TestEnv();
        env.Host.Reachable = false;
        var unreachable = await Setup(env).TestAsync(new ShareCredential("user", "right"), env.Location);
        env.Host.Reachable = true;
        var wrong = await Setup(env).TestAsync(new ShareCredential("user", "wrong"), env.Location);

        Assert.Single(unreachable);
        Assert.Equal(CheckStatus.Failed, unreachable[0].Status);
        Assert.Equal(CheckStatus.Failed, wrong[^1].Status);
        Assert.False(SetupService.CanSave(unreachable));
        Assert.False(SetupService.CanSave(wrong));
    }

    [Fact]
    public async Task Explorer_access_without_app_is_a_warning_but_can_still_save()
    {
        using var env = new TestEnv();
        env.Outside.CanOpen = true;

        var checks = await Setup(env).TestAsync(new ShareCredential("user", "right"), env.Location);

        Assert.Equal(CheckStatus.Warning, checks[^1].Status);
        Assert.True(SetupService.CanSave(checks));
    }
}

public class LocalStoreTests
{
    [Fact]
    public async Task Preview_cache_reuses_fresh_copy_and_marks_it_read_only()
    {
        using var env = new TestEnv();
        env.AddFile("a.pdf", "v1");
        var share = new CountingShare(new FileSystemShareAccess(new PassThroughContext()));
        var cache = new PreviewCache(env.Paths, share);
        var item = (await share.ListAsync(env.Location.DocumentsRoot))[0];

        var first = await cache.GetLocalCopyAsync(item);
        var second = await cache.GetLocalCopyAsync(item);

        Assert.Equal(first, second);
        Assert.Equal(1, share.Copies);
        Assert.True(File.GetAttributes(first).HasFlag(FileAttributes.ReadOnly));

        env.AddFile("a.pdf", "v2 longer", new DateTime(2026, 12, 15));
        var changed = (await share.ListAsync(env.Location.DocumentsRoot))[0];
        await cache.GetLocalCopyAsync(changed);

        Assert.Equal(2, share.Copies);
        Assert.Equal("v2 longer", File.ReadAllText(first));
    }

    [Fact]
    public void Recent_files_dedupe_and_cap()
    {
        using var env = new TestEnv();
        var store = new RecentFilesStore(env.Paths, max: 3);
        var t = new DateTime(2026, 12, 1);
        FsItem Item(string n) => new(n, Path.Combine("/x", n), false, 1, t);

        store.Add(Item("a"), "/x", t);
        store.Add(Item("b"), "/x", t);
        store.Add(Item("a"), "/x", t);
        store.Add(Item("c"), "/x", t);
        var list = store.Add(Item("d"), "/x", t);

        Assert.Equal(["d", "c", "a"], list.Select(r => r.Name));
        Assert.Equal(["d", "c", "a"], store.Load().Select(r => r.Name));
    }

    [Fact]
    public void Settings_default_to_company_share_and_author_email()
    {
        using var env = new TestEnv();
        var fresh = new SettingsStore(new AppPaths(Path.Combine(env.Root, "none"), env.Root)).Load();

        Assert.Equal(@"\\192.168.0.26\control-ds", fresh.ShareRoot);
        Assert.Equal("3 CONTROL DRAWINGS", fresh.DocumentsFolder);
        Assert.Equal("premwit@daihen.co.th", fresh.AuthorEmail);
    }

    [Fact]
    public void Unique_path_adds_a_number()
    {
        using var env = new TestEnv();
        File.WriteAllText(Path.Combine(env.Downloads, "a.pdf"), "");
        File.WriteAllText(Path.Combine(env.Downloads, "a (1).pdf"), "");

        Assert.Equal(Path.Combine(env.Downloads, "a (2).pdf"), LocalFiles.UniquePath(env.Downloads, "a.pdf"));
    }
}
