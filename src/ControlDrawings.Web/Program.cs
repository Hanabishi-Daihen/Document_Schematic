using System.IO.Compression;
using System.Net;
using System.Text;
using ControlDrawings.Core;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;

var builder = WebApplication.CreateBuilder(args);

// ตั้งค่าผ่าน environment variable (ดู compose.yaml)
builder.Services.AddSingleton(sp => AppOptions.From(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton(sp =>
{
    var o = sp.GetRequiredService<AppOptions>();
    return new Library(o.LibraryRoot, o.LibraryName);
});
builder.Services.AddSingleton(sp => new DeviceRegistry(sp.GetRequiredService<AppOptions>().ConfigDir, () => DateTime.UtcNow));
builder.Services.AddSingleton(sp => new AdminAuth(sp.GetRequiredService<AppOptions>().AdminPassword, () => DateTime.UtcNow));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

var app = builder.Build();

const string DeviceCookie = "cd_device";
const string AdminCookie = "cd_admin";
var contentTypes = new FileExtensionContentTypeProvider();

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "SAMEORIGIN";
    h["Referrer-Policy"] = "no-referrer";
    // คำขอที่เปลี่ยนข้อมูลต้องมาจากหน้าเว็บของเราเอง (header นี้ส่งข้ามเว็บไม่ได้โดยไม่ผ่าน CORS)
    if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)
        && ctx.Request.Headers["X-Requested-With"] != "control-drawings")
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});

// หน้าเว็บ: ไฟล์ HTML ได้ CSP และไม่ cache (ใช้ทั้งไฟล์ static และ fallback ของ SPA)
var staticOptions = new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        if (c.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            c.Context.Response.Headers.ContentSecurityPolicy =
                "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'";
            c.Context.Response.Headers.CacheControl = "no-cache";
        }
    },
};
app.UseDefaultFiles();
app.UseStaticFiles(staticOptions);
app.UseRouting();

Device? CurrentDevice(HttpContext ctx) =>
    ctx.RequestServices.GetRequiredService<DeviceRegistry>().FindByToken(ctx.Request.Cookies[DeviceCookie]);

bool IsAdmin(HttpContext ctx) =>
    ctx.RequestServices.GetRequiredService<AdminAuth>().IsValid(ctx.Request.Cookies[AdminCookie]);

bool CanRead(HttpContext ctx) => CurrentDevice(ctx) is not null || IsAdmin(ctx);

string ClientIp(HttpContext ctx) => ctx.Connection.RemoteIpAddress is { } ip
    ? (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString()
    : "unknown";

IResult NotRegistered() => Results.Json(new { error = "ยังไม่ได้ Login เข้าระบบ ให้ติดต่อผู้เขียนโปรแกรม" }, statusCode: 401);

IResult LibraryError(ShareException ex) => ex.Kind == ShareErrorKind.NotFound
    ? Results.Json(new { error = ex.Message }, statusCode: 404)
    : Results.Json(new { error = ex.Message }, statusCode: 503);

object ToDto(LibraryItem i) => new
{
    i.Name,
    Path = i.RelativePath,
    i.IsFolder,
    i.Size,
    SizeText = i.IsFolder ? "" : Naming.FormatSize(i.Size),
    Modified = i.ModifiedUtc,
    i.Extension,
    Kind = i.Kind.ToString(),
    i.CanPreview,
};

CookieOptions CookieFor(TimeSpan lifetime, HttpContext ctx) => new()
{
    HttpOnly = true,
    SameSite = SameSiteMode.Strict,
    Secure = ctx.Request.IsHttps,
    Path = "/",
    MaxAge = lifetime,
    IsEssential = true,
};

var api = app.MapGroup("/api");

api.MapGet("/session", (HttpContext ctx, Library lib, AdminAuth auth, AppOptions options) =>
{
    var device = CurrentDevice(ctx);
    return Results.Json(new
    {
        Registered = device is not null,
        DeviceName = device?.Name,
        IsAdmin = IsAdmin(ctx),
        AdminConfigured = auth.IsConfigured,
        AuthorEmail = options.AuthorEmail,
        ClientIp = ClientIp(ctx),
        LibraryName = lib.DisplayName,
        LibraryAvailable = lib.IsAvailable,
    });
});

api.MapGet("/series", (HttpContext ctx, Library lib) =>
{
    if (!CanRead(ctx)) return NotRegistered();
    try
    {
        return Results.Json(lib.Series().Select(s => new
        {
            s.Code, s.Name, Path = s.RelativePath, s.ProjectCount, Modified = s.ModifiedUtc,
        }));
    }
    catch (ShareException ex)
    {
        return LibraryError(ex);
    }
});

api.MapGet("/list", (HttpContext ctx, Library lib, string? path) =>
{
    if (!CanRead(ctx)) return NotRegistered();
    try
    {
        var rel = (path ?? "").Trim('/');
        var items = lib.List(rel);
        var crumbs = new List<object> { new { Name = lib.DisplayName, Path = "" } };
        var acc = "";
        foreach (var part in rel.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            acc = acc.Length == 0 ? part : acc + "/" + part;
            crumbs.Add(new { Name = part, Path = acc });
        }
        return Results.Json(new
        {
            Path = rel,
            Name = crumbs.Count > 1 ? rel.Split('/')[^1] : lib.DisplayName,
            Crumbs = crumbs,
            Items = items.Select(ToDto),
        });
    }
    catch (ShareException ex)
    {
        return LibraryError(ex);
    }
});

// เปิดดู (PDF/รูป) หรือดาวน์โหลดไฟล์ — ไฟล์ชนิดอื่นบังคับดาวน์โหลดเสมอ (กันไฟล์ HTML/SVG ทำงานในหน้าเว็บ)
api.MapGet("/file", (HttpContext ctx, Library lib, string? path, bool? download) =>
{
    if (!CanRead(ctx)) return NotRegistered();
    try
    {
        var file = lib.GetFile(path ?? "");
        var inline = download != true && LibraryItem.KindOf(file.Extension.TrimStart('.')) is FileKind.Pdf or FileKind.Image
                     && !file.Extension.Equals(".svg", StringComparison.OrdinalIgnoreCase);
        if (!contentTypes.TryGetContentType(file.Name, out var type)) type = "application/octet-stream";
        if (!inline && type.StartsWith("text/", StringComparison.Ordinal)) type = "application/octet-stream";
        ctx.Response.Headers.ContentDisposition = ContentDisposition(inline ? "inline" : "attachment", file.Name);
        ctx.Response.Headers.CacheControl = "private, no-cache";
        return Results.File(file.FullName, type, enableRangeProcessing: true,
            lastModified: file.LastWriteTimeUtc);
    }
    catch (ShareException ex)
    {
        return LibraryError(ex);
    }
});

// ดาวน์โหลดทั้งโฟลเดอร์เป็น zip (สร้างระหว่างส่ง ไม่เขียนไฟล์ชั่วคราวลงเซิร์ฟเวอร์)
api.MapGet("/zip", async (HttpContext ctx, Library lib, string? path) =>
{
    if (!CanRead(ctx)) { await NotRegistered().ExecuteAsync(ctx); return; }
    IReadOnlyList<(LibraryItem Item, FileInfo File)> files;
    string name;
    try
    {
        var rel = (path ?? "").Trim('/');
        files = lib.FilesUnder(rel);
        name = rel.Length == 0 ? lib.DisplayName : rel.Split('/')[^1];
    }
    catch (ShareException ex)
    {
        await LibraryError(ex).ExecuteAsync(ctx);
        return;
    }
    var prefix = (path ?? "").Trim('/');
    ctx.Features.Get<IHttpBodyControlFeature>()!.AllowSynchronousIO = true;
    ctx.Response.ContentType = "application/zip";
    ctx.Response.Headers.ContentDisposition = ContentDisposition("attachment", name + ".zip");
    using var zip = new ZipArchive(ctx.Response.Body, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
    foreach (var (item, file) in files)
    {
        ctx.RequestAborted.ThrowIfCancellationRequested();
        var entryName = prefix.Length == 0 ? item.RelativePath : item.RelativePath[(prefix.Length + 1)..];
        var entry = zip.CreateEntry(entryName, CompressionLevel.Fastest);
        entry.LastWriteTime = file.LastWriteTime;
        await using var source = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, true);
        await using var target = entry.Open();
        await source.CopyToAsync(target, ctx.RequestAborted);
    }
});

// ---------- ผู้เขียนโปรแกรม ----------

api.MapPost("/admin/login", (HttpContext ctx, AdminAuth auth, LoginRequest body) =>
{
    var (result, session) = auth.Login(body.Password, ClientIp(ctx));
    switch (result)
    {
        case AdminAuth.LoginResult.Ok:
            ctx.Response.Cookies.Append(AdminCookie, session!, CookieFor(AdminAuth.SessionLifetime, ctx));
            return Results.Json(new { ok = true });
        case AdminAuth.LoginResult.LockedOut:
            return Results.Json(new { error = "ใส่รหัสผิดหลายครั้งเกินไป กรุณารอ 10 นาที" }, statusCode: 429);
        case AdminAuth.LoginResult.NotConfigured:
            return Results.Json(new { error = "ยังไม่ได้ตั้งรหัสผ่านผู้เขียนโปรแกรม (ADMIN_PASSWORD อย่างน้อย 8 ตัวอักษร) ในการตั้งค่า container" }, statusCode: 503);
        default:
            return Results.Json(new { error = "รหัสผ่านไม่ถูกต้อง" }, statusCode: 401);
    }
});

api.MapPost("/admin/logout", (HttpContext ctx, AdminAuth auth) =>
{
    auth.Logout(ctx.Request.Cookies[AdminCookie]);
    ctx.Response.Cookies.Delete(AdminCookie, new CookieOptions { Path = "/" });
    return Results.Json(new { ok = true });
});

api.MapPost("/admin/register", (HttpContext ctx, DeviceRegistry registry, RegisterRequest body) =>
{
    if (!IsAdmin(ctx)) return Results.Json(new { error = "ต้องเข้าสู่ระบบผู้เขียนโปรแกรมก่อน" }, statusCode: 401);
    try
    {
        var (device, token) = registry.Register(body.Name ?? "", ClientIp(ctx));
        ctx.Response.Cookies.Append(DeviceCookie, token, CookieFor(TimeSpan.FromDays(3650), ctx));
        return Results.Json(new { ok = true, device.Name });
    }
    catch (ArgumentException ex)
    {
        return Results.Json(new { error = ex.Message.Split(" (")[0] }, statusCode: 400);
    }
});

api.MapGet("/admin/devices", (HttpContext ctx, DeviceRegistry registry) =>
{
    if (!IsAdmin(ctx)) return Results.Json(new { error = "ต้องเข้าสู่ระบบผู้เขียนโปรแกรมก่อน" }, statusCode: 401);
    var current = CurrentDevice(ctx)?.Id;
    return Results.Json(registry.All().Select(d => new
    {
        d.Id, d.Name, Created = d.CreatedUtc, LastSeen = d.LastSeenUtc, d.CreatedFromIp, IsThisBrowser = d.Id == current,
    }));
});

api.MapDelete("/admin/devices/{id}", (HttpContext ctx, DeviceRegistry registry, string id) =>
{
    if (!IsAdmin(ctx)) return Results.Json(new { error = "ต้องเข้าสู่ระบบผู้เขียนโปรแกรมก่อน" }, statusCode: 401);
    return registry.Revoke(id) ? Results.Json(new { ok = true }) : Results.NotFound();
});

app.MapGet("/healthz", (Library lib) => lib.IsAvailable ? Results.Text("ok") : Results.Text("library not mounted", statusCode: 503));
app.MapFallbackToFile("index.html", staticOptions);

app.Run();

static string ContentDisposition(string kind, string fileName)
{
    var ascii = new string(fileName.Select(c => c is >= ' ' and < (char)127 and not '"' and not '\\' ? c : '_').ToArray());
    return $"{kind}; filename=\"{ascii}\"; filename*=UTF-8''{Uri.EscapeDataString(fileName)}";
}

public sealed record AppOptions(string LibraryRoot, string LibraryName, string ConfigDir, string AuthorEmail, string AdminPassword)
{
    public static AppOptions From(IConfiguration c) => new(
        c["LIBRARY_ROOT"] ?? "/data",
        c["LIBRARY_NAME"] ?? "3 CONTROL DRAWINGS",
        c["CONFIG_DIR"] ?? "/config",
        c["AUTHOR_EMAIL"] ?? "premwit@daihen.co.th",
        c["ADMIN_PASSWORD"] ?? "");
}

public sealed record LoginRequest(string? Password);
public sealed record RegisterRequest(string? Name);

public partial class Program;
