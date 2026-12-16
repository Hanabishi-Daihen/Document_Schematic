using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace ControlDrawings.Tests;

/// <summary>ทดสอบเว็บเซิร์ฟเวอร์ทั้งระบบ — คลังแบบเป็นโฟลเดอร์ชั่วคราว</summary>
public sealed class WebTests : IDisposable
{
    private const string Password = "correct-horse-battery";
    private readonly TempLibrary _lib = new();
    private readonly WebApplicationFactory<Program> _factory;

    public WebTests()
    {
        _lib.Add("EDPxxx Projects/EDP0009/EDP0009 SLD Rev.B.pdf", "%PDF-1.4 test");
        _lib.Add("EDPxxx Projects/EDP0009/sub/layout.dwg", "dwg");
        _lib.Add("EDPxxx Projects/EDP0009/page.html", "<script>alert(1)</script>");
        _lib.Add("PPxxxxx Projects/PP00231/wiring.pdf", "%PDF wiring");
        File.WriteAllText(Path.Combine(_lib.Root, "secret.txt"), "outside");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("LIBRARY_ROOT", _lib.LibraryRoot);
            b.UseSetting("CONFIG_DIR", _lib.ConfigDir);
            b.UseSetting("ADMIN_PASSWORD", Password);
            b.UseSetting("AUTHOR_EMAIL", "premwit@daihen.co.th");
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        _lib.Dispose();
    }

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

    private static async Task<HttpResponseMessage> Post(HttpClient c, string url, object body, bool withHeader = true)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (withHeader) req.Headers.Add("X-Requested-With", "control-drawings");
        return await c.SendAsync(req);
    }

    private async Task<HttpClient> RegisteredClient(string name = "PC-ENG-014")
    {
        var c = Client();
        Assert.Equal(HttpStatusCode.OK, (await Post(c, "/api/admin/login", new { password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(c, "/api/admin/register", new { name })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(c, "/api/admin/logout", new { })).StatusCode);
        return c;
    }

    private static async Task<JsonElement> Json(HttpClient c, string url) =>
        JsonDocument.Parse(await c.GetStringAsync(url)).RootElement;

    [Fact]
    public async Task Unregistered_browser_sees_not_logged_in_and_cannot_read()
    {
        var c = Client();

        var session = await Json(c, "/api/session");
        Assert.False(session.GetProperty("registered").GetBoolean());
        Assert.Equal("premwit@daihen.co.th", session.GetProperty("authorEmail").GetString());
        Assert.True(session.GetProperty("libraryAvailable").GetBoolean());

        foreach (var url in new[] { "/api/series", "/api/list?path=", "/api/file?path=PPxxxxx%20Projects/PP00231/wiring.pdf", "/api/zip?path=" })
        {
            var res = await c.GetAsync(url);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            Assert.Contains("ยังไม่ได้ Login เข้าระบบ", await res.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Registered_browser_lists_series_and_folders_even_after_admin_logout()
    {
        var c = await RegisteredClient();

        var session = await Json(c, "/api/session");
        Assert.True(session.GetProperty("registered").GetBoolean());
        Assert.False(session.GetProperty("isAdmin").GetBoolean());
        Assert.Equal("PC-ENG-014", session.GetProperty("deviceName").GetString());

        var series = await Json(c, "/api/series");
        Assert.Equal(["EDP", "PP"], series.EnumerateArray().Select(s => s.GetProperty("code").GetString()));

        var list = await Json(c, "/api/list?path=EDPxxx%20Projects/EDP0009");
        Assert.Equal("EDP0009", list.GetProperty("name").GetString());
        Assert.Equal(["3 CONTROL DRAWINGS", "EDPxxx Projects", "EDP0009"],
            list.GetProperty("crumbs").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal(["sub", "EDP0009 SLD Rev.B.pdf", "page.html"],
            list.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.DoesNotContain(_lib.Root, list.ToString());
    }

    [Fact]
    public async Task Pdf_opens_inline_and_other_files_are_forced_to_download()
    {
        var c = await RegisteredClient();

        var pdf = await c.GetAsync("/api/file?path=EDPxxx%20Projects/EDP0009/EDP0009%20SLD%20Rev.B.pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.Equal("inline", pdf.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("EDP0009 SLD Rev.B.pdf", pdf.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal("%PDF-1.4 test", await pdf.Content.ReadAsStringAsync());

        var download = await c.GetAsync("/api/file?path=EDPxxx%20Projects/EDP0009/EDP0009%20SLD%20Rev.B.pdf&download=true");
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);

        var html = await c.GetAsync("/api/file?path=EDPxxx%20Projects/EDP0009/page.html");
        Assert.Equal("attachment", html.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("application/octet-stream", html.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", html.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("EDPxxx%20Projects/../../secret.txt")]
    [InlineData("%2Fetc%2Fpasswd")]
    [InlineData("..%5Csecret.txt")]
    public async Task Paths_outside_the_library_are_not_found(string path)
    {
        var c = await RegisteredClient();

        var res = await c.GetAsync("/api/file?path=" + path);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.DoesNotContain("outside", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Folder_downloads_as_zip_with_relative_entries()
    {
        var c = await RegisteredClient();

        var res = await c.GetAsync("/api/zip?path=EDPxxx%20Projects/EDP0009");
        Assert.Equal("application/zip", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal("EDP0009.zip", res.Content.Headers.ContentDisposition?.FileNameStar);
        using var zip = new ZipArchive(await res.Content.ReadAsStreamAsync());

        Assert.Equal(["EDP0009 SLD Rev.B.pdf", "page.html", "sub/layout.dwg"], zip.Entries.Select(e => e.FullName).Order());
        using var reader = new StreamReader(zip.GetEntry("sub/layout.dwg")!.Open());
        Assert.Equal("dwg", await reader.ReadToEndAsync());
    }

    [Fact]
    public async Task Admin_login_errors_and_device_management()
    {
        var c = Client();
        var wrong = await Post(c, "/api/admin/login", new { password = "nope" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Contains("รหัสผ่านไม่ถูกต้อง", await wrong.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/admin/devices")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(c, "/api/admin/register", new { name = "x" })).StatusCode);

        var user = await RegisteredClient("PC-QC-002");
        Assert.Equal(HttpStatusCode.OK, (await Post(c, "/api/admin/login", new { password = Password })).StatusCode);
        var devices = await Json(c, "/api/admin/devices");
        var id = devices.EnumerateArray().Single().GetProperty("id").GetString();
        Assert.Equal("PC-QC-002", devices[0].GetProperty("name").GetString());

        var del = new HttpRequestMessage(HttpMethod.Delete, "/api/admin/devices/" + id);
        del.Headers.Add("X-Requested-With", "control-drawings");
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(del)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync("/api/series")).StatusCode);
    }

    [Fact]
    public async Task Requests_that_change_data_need_the_app_header()
    {
        var c = Client();

        var res = await Post(c, "/api/admin/login", new { password = Password }, withHeader: false);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Spa_and_static_files_are_served_with_security_headers()
    {
        var c = Client();

        var index = await c.GetAsync("/");
        var html = await index.Content.ReadAsStringAsync();
        Assert.Contains("<title>Control Drawings</title>", html);
        Assert.Contains("default-src 'self'", index.Headers.GetValues("Content-Security-Policy").Single());
        Assert.DoesNotContain("http", html.Replace("http-equiv", ""));

        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/fonts/ibm-plex-sans-thai-thai-400-normal.woff2")).StatusCode);
        Assert.Contains("<title>Control Drawings</title>", await c.GetStringAsync("/browse/anything"));
        Assert.Equal("ok", await c.GetStringAsync("/healthz"));
    }

    [Fact]
    public async Task Admin_without_configured_password_gets_clear_message()
    {
        using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("LIBRARY_ROOT", _lib.LibraryRoot);
            b.UseSetting("CONFIG_DIR", _lib.ConfigDir);
            b.UseSetting("ADMIN_PASSWORD", "");
        });
        var c = f.CreateClient();

        var res = await Post(c, "/api/admin/login", new { password = "" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("ADMIN_PASSWORD", await res.Content.ReadAsStringAsync());
    }
}
