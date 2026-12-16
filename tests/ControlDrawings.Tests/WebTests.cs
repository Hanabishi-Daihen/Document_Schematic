using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace ControlDrawings.Tests;

/// <summary>ทดสอบเว็บเซิร์ฟเวอร์ทั้งระบบ — share และโฟลเดอร์กลางเป็นโฟลเดอร์ชั่วคราว</summary>
public sealed class WebTests : IDisposable
{
    private const string AdminPassword = "correct-horse-battery";
    private readonly TempLibrary _lib = new();
    private readonly WebApplicationFactory<Program> _factory;

    public WebTests()
    {
        _lib.Add("EDPxxx Projects/EDP0009/EDP0009 SLD Rev.B.pdf", "%PDF-1.4 test");
        _lib.Add("EDPxxx Projects/EDP0009/sub/layout.dwg", "dwg");
        _lib.Add("EDPxxx Projects/EDP0009/page.html", "<script>alert(1)</script>");
        _lib.Add("PPxxxxx Projects/PP00231/wiring.pdf", "%PDF wiring");
        Directory.CreateDirectory(Path.Combine(_lib.ShareRoot, "Other Folder", "Archive"));
        File.WriteAllText(Path.Combine(_lib.ShareRoot, "Other Folder", "Archive", "old.pdf"), "old");
        File.WriteAllText(Path.Combine(_lib.Root, "secret.txt"), "outside");
        _factory = Factory(AdminPassword);
    }

    private WebApplicationFactory<Program> Factory(string adminPassword) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("SHARE_ROOT", _lib.ShareRoot);
            b.UseSetting("SHARE_DISPLAY", @"\\192.168.0.26\control-ds");
            b.UseSetting("CONFIG_DIR", _lib.ConfigDir);
            b.UseSetting("ADMIN_PASSWORD", adminPassword);
        });

    public void Dispose()
    {
        _factory.Dispose();
        _lib.Dispose();
    }

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

    private static Task<HttpResponseMessage> Post(HttpClient c, string url, object body, bool withHeader = true)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (withHeader) req.Headers.Add("X-Requested-With", "control-drawings");
        return c.SendAsync(req);
    }

    private static async Task<JsonElement> Json(HttpClient c, string url) =>
        JsonDocument.Parse(await c.GetStringAsync(url)).RootElement;

    private async Task<HttpClient> Admin()
    {
        var c = Client();
        Assert.Equal(HttpStatusCode.OK, (await Post(c, "/api/admin/login", new { password = AdminPassword })).StatusCode);
        return c;
    }

    private async Task SetViewer(string user = "eng", string password = "secret1")
    {
        var admin = await Admin();
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, "/api/admin/viewer", new { user, password })).StatusCode);
    }

    private async Task<HttpClient> LoggedIn()
    {
        await SetViewer();
        var c = Client();
        Assert.Equal(HttpStatusCode.OK, (await Post(c, "/api/login", new { user = "eng", password = "secret1" })).StatusCode);
        return c;
    }

    [Fact]
    public async Task New_machine_must_enter_user_and_password()
    {
        await SetViewer();
        var c = Client();

        var session = await Json(c, "/api/session");
        Assert.Equal(JsonValueKind.Null, session.GetProperty("user").ValueKind);
        Assert.True(session.GetProperty("viewerConfigured").GetBoolean());
        Assert.True(session.GetProperty("folderReady").GetBoolean());
        Assert.Equal(@"\\192.168.0.26\control-ds", session.GetProperty("sharePath").GetString());
        Assert.Equal(@"\\192.168.0.26\control-ds\3 CONTROL DRAWINGS", session.GetProperty("folderPath").GetString());

        foreach (var url in new[] { "/api/list?path=", "/api/search?q=edp", "/api/file?path=PPxxxxx%20Projects/PP00231/wiring.pdf", "/api/zip?path=" })
        {
            var res = await c.GetAsync(url);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            Assert.Contains("กรุณาใส่ User และ Password", await res.Content.ReadAsStringAsync());
        }

        var wrong = await Post(c, "/api/login", new { user = "eng", password = "nope" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Contains("User หรือ Password ไม่ถูกต้อง", await wrong.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, (await Post(c, "/api/login", new { user = "eng", password = "secret1" })).StatusCode);
        Assert.Equal("eng", (await Json(c, "/api/session")).GetProperty("user").GetString());
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/list?path=")).StatusCode);
    }

    [Fact]
    public async Task Without_viewer_account_login_explains_setup_needed()
    {
        var res = await Post(Client(), "/api/login", new { user = "eng", password = "secret1" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("ยังไม่ได้ตั้ง User/Password", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Changing_password_disconnects_remembered_machines()
    {
        var c = await LoggedIn();
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/list?path=")).StatusCode);

        await SetViewer("eng", "secret2");

        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/list?path=")).StatusCode);
    }

    [Fact]
    public async Task Scan_and_search_all_subfolders_and_files()
    {
        var c = await LoggedIn();
        var scan = await Post(c, "/api/scan", new { });
        var info = JsonDocument.Parse(await scan.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(4, info.GetProperty("files").GetInt32());
        Assert.Equal(5, info.GetProperty("folders").GetInt32());

        var found = await Json(c, "/api/search?q=sld");
        Assert.Equal(["EDPxxx Projects/EDP0009/EDP0009 SLD Rev.B.pdf"],
            found.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("path").GetString()));
        Assert.Empty((await Json(c, "/api/search?q=old")).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Browse_view_and_download()
    {
        var c = await LoggedIn();

        var list = await Json(c, "/api/list?path=EDPxxx%20Projects/EDP0009");
        Assert.Equal(["3 CONTROL DRAWINGS", "EDPxxx Projects", "EDP0009"],
            list.GetProperty("crumbs").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.DoesNotContain(_lib.Root, list.ToString());

        var pdf = await c.GetAsync("/api/file?path=EDPxxx%20Projects/EDP0009/EDP0009%20SLD%20Rev.B.pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.Equal("inline", pdf.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("%PDF-1.4 test", await pdf.Content.ReadAsStringAsync());

        var html = await c.GetAsync("/api/file?path=EDPxxx%20Projects/EDP0009/page.html");
        Assert.Equal("attachment", html.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("application/octet-stream", html.Content.Headers.ContentType?.MediaType);

        var zipRes = await c.GetAsync("/api/zip?path=EDPxxx%20Projects/EDP0009");
        using var zip = new ZipArchive(await zipRes.Content.ReadAsStreamAsync());
        Assert.Equal(["EDP0009 SLD Rev.B.pdf", "page.html", "sub/layout.dwg"], zip.Entries.Select(e => e.FullName).Order());
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("../Other%20Folder/Archive/old.pdf")]
    [InlineData("EDPxxx%20Projects/../../secret.txt")]
    [InlineData("%2Fetc%2Fpasswd")]
    [InlineData("..%5Csecret.txt")]
    public async Task Paths_outside_the_central_folder_are_not_found(string path)
    {
        var c = await LoggedIn();

        var res = await c.GetAsync("/api/file?path=" + path);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Admin_picks_another_central_folder()
    {
        var admin = await Admin();
        var top = await Json(admin, "/api/admin/folders?path=");
        Assert.Equal(["3 CONTROL DRAWINGS", "Other Folder"], top.GetProperty("folders").EnumerateArray().Select(f => f.GetProperty("name").GetString()));

        var bad = await Post(admin, "/api/admin/folder", new { path = "../" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var ok = await Post(admin, "/api/admin/folder", new { path = "Other Folder/Archive" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = JsonDocument.Parse(await ok.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(@"\\192.168.0.26\control-ds\Other Folder\Archive", body.GetProperty("folderPath").GetString());
        Assert.Equal(1, body.GetProperty("scan").GetProperty("files").GetInt32());

        var list = await Json(admin, "/api/list?path=");
        Assert.Equal(["old.pdf"], list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task Settings_need_admin_and_header()
    {
        var c = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/admin/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(c, "/api/admin/folder", new { path = "Other Folder" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(c, "/api/admin/viewer", new { user = "x", password = "123456" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(c, "/api/admin/login", new { password = AdminPassword }, withHeader: false)).StatusCode);
    }

    [Fact]
    public async Task Admin_without_configured_password_gets_clear_message()
    {
        using var f = Factory("");
        var res = await Post(f.CreateClient(), "/api/admin/login", new { password = "" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("ADMIN_PASSWORD", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Spa_and_static_files_are_served_with_security_headers()
    {
        var c = Client();

        var index = await c.GetAsync("/");
        Assert.Contains("<title>Control Drawings</title>", await index.Content.ReadAsStringAsync());
        Assert.Contains("default-src 'self'", index.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/fonts/ibm-plex-sans-thai-thai-400-normal.woff2")).StatusCode);
        Assert.Equal("ok", await c.GetStringAsync("/healthz"));
    }
}
