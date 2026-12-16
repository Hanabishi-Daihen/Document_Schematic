using System.IO.Compression;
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
    return new SettingsStore(o.ConfigDir, o.DefaultFolder);
});
builder.Services.AddSingleton(sp => new ViewerAuth(sp.GetRequiredService<SettingsStore>(),
    sp.GetRequiredService<AppOptions>().ConfigDir, () => DateTime.UtcNow));
builder.Services.AddSingleton(sp => new AdminAuth(sp.GetRequiredService<AppOptions>().AdminPassword, () => DateTime.UtcNow));
builder.Services.AddSingleton<LibraryState>();
builder.Services.AddHostedService<PeriodicScan>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

var app = builder.Build();

const string ViewerCookie = "cd_login";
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

string? CurrentUser(HttpContext ctx) =>
    ctx.RequestServices.GetRequiredService<ViewerAuth>().Validate(ctx.Request.Cookies[ViewerCookie]);

bool IsAdmin(HttpContext ctx) =>
    ctx.RequestServices.GetRequiredService<AdminAuth>().IsValid(ctx.Request.Cookies[AdminCookie]);

bool CanRead(HttpContext ctx) => CurrentUser(ctx) is not null || IsAdmin(ctx);

string ClientIp(HttpContext ctx) => ctx.Connection.RemoteIpAddress is { } ip
    ? (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString()
    : "unknown";

IResult NotLoggedIn() => Results.Json(new { error = "ยังไม่ได้เชื่อมต่อ กรุณาใส่ User และ Password" }, statusCode: 401);
IResult NotAdmin() => Results.Json(new { error = "ต้องเข้าสู่ระบบผู้เขียนโปรแกรมก่อน" }, statusCode: 401);
IResult NoFolder() => Results.Json(new { error = "ผู้เขียนโปรแกรมยังไม่ได้เลือกโฟลเดอร์กลาง หรือเปิดโฟลเดอร์ไม่ได้" }, statusCode: 503);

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

IResult LoginResponse(LoginResult result, Func<IResult> ok, string notConfigured) => result switch
{
    LoginResult.Ok => ok(),
    LoginResult.LockedOut => Results.Json(new { error = "ใส่รหัสผิดหลายครั้งเกินไป กรุณารอ 10 นาที" }, statusCode: 429),
    LoginResult.NotConfigured => Results.Json(new { error = notConfigured }, statusCode: 503),
    _ => Results.Json(new { error = "User หรือ Password ไม่ถูกต้อง" }, statusCode: 401),
};

object ScanInfo(LibraryState state) => new
{
    ScannedAt = state.Index.ScannedAtUtc == DateTime.MinValue ? (DateTime?)null : state.Index.ScannedAtUtc,
    Files = state.Index.FileCount,
    Folders = state.Index.FolderCount,
    state.IsScanning,
    state.Index.Error,
};

var api = app.MapGroup("/api");

api.MapGet("/session", (HttpContext ctx, LibraryState state, SettingsStore settings, AdminAuth admin, AppOptions o) =>
{
    var s = settings.Load();
    return Results.Json(new
    {
        User = CurrentUser(ctx),
        IsAdmin = IsAdmin(ctx),
        AdminConfigured = admin.IsConfigured,
        ViewerConfigured = s.HasViewerAccount,
        FolderReady = state.Library is { IsAvailable: true },
        SharePath = o.ShareDisplay,
        FolderPath = state.DisplayPath,
        FolderName = state.Library?.DisplayName,
        o.AuthorEmail,
        ClientIp = ClientIp(ctx),
        Scan = ScanInfo(state),
    });
});

api.MapPost("/login", (HttpContext ctx, ViewerAuth auth, LoginRequest body) =>
{
    var (result, token) = auth.Login(body.User, body.Password, ClientIp(ctx));
    return LoginResponse(result, () =>
    {
        ctx.Response.Cookies.Append(ViewerCookie, token!, CookieFor(ViewerAuth.TokenLifetime, ctx));
        return Results.Json(new { ok = true });
    }, "ผู้เขียนโปรแกรมยังไม่ได้ตั้ง User/Password ของระบบ");
});

api.MapPost("/logout", (HttpContext ctx) =>
{
    ctx.Response.Cookies.Delete(ViewerCookie, new CookieOptions { Path = "/" });
    return Results.Json(new { ok = true });
});

api.MapGet("/list", (HttpContext ctx, LibraryState state, string? path) =>
{
    if (!CanRead(ctx)) return NotLoggedIn();
    if (state.Library is not { IsAvailable: true } lib) return NoFolder();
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

api.MapGet("/search", (HttpContext ctx, LibraryState state, string? q) =>
{
    if (!CanRead(ctx)) return NotLoggedIn();
    var results = state.Index.Search(q ?? "");
    return Results.Json(new { Query = q ?? "", Items = results.Select(ToDto), Scan = ScanInfo(state) });
});

api.MapPost("/scan", async (HttpContext ctx, LibraryState state) =>
{
    if (!CanRead(ctx)) return NotLoggedIn();
    await state.RescanAsync();
    return Results.Json(ScanInfo(state));
});

// เปิดดู (PDF/รูป) หรือดาวน์โหลดไฟล์ — ไฟล์ชนิดอื่นบังคับดาวน์โหลดเสมอ (กันไฟล์ HTML/SVG ทำงานในหน้าเว็บ)
api.MapGet("/file", (HttpContext ctx, LibraryState state, string? path, bool? download) =>
{
    if (!CanRead(ctx)) return NotLoggedIn();
    if (state.Library is not { IsAvailable: true } lib) return NoFolder();
    try
    {
        var file = lib.GetFile(path ?? "");
        var inline = download != true && LibraryItem.KindOf(file.Extension.TrimStart('.')) is FileKind.Pdf or FileKind.Image;
        if (!contentTypes.TryGetContentType(file.Name, out var type)) type = "application/octet-stream";
        if (!inline && type.StartsWith("text/", StringComparison.Ordinal)) type = "application/octet-stream";
        ctx.Response.Headers.ContentDisposition = ContentDisposition(inline ? "inline" : "attachment", file.Name);
        ctx.Response.Headers.CacheControl = "private, no-cache";
        return Results.File(file.FullName, type, enableRangeProcessing: true, lastModified: file.LastWriteTimeUtc);
    }
    catch (ShareException ex)
    {
        return LibraryError(ex);
    }
});

// ดาวน์โหลดทั้งโฟลเดอร์เป็น zip (สร้างระหว่างส่ง ไม่เขียนไฟล์ชั่วคราวลงเซิร์ฟเวอร์)
api.MapGet("/zip", async (HttpContext ctx, LibraryState state, string? path) =>
{
    if (!CanRead(ctx)) { await NotLoggedIn().ExecuteAsync(ctx); return; }
    if (state.Library is not { IsAvailable: true } lib) { await NoFolder().ExecuteAsync(ctx); return; }
    var prefix = (path ?? "").Trim('/');
    IReadOnlyList<(LibraryItem Item, FileInfo File)> files;
    try
    {
        files = lib.FilesUnder(prefix);
    }
    catch (ShareException ex)
    {
        await LibraryError(ex).ExecuteAsync(ctx);
        return;
    }
    var name = prefix.Length == 0 ? lib.DisplayName : prefix.Split('/')[^1];
    ctx.Features.Get<IHttpBodyControlFeature>()!.AllowSynchronousIO = true;
    ctx.Response.ContentType = "application/zip";
    ctx.Response.Headers.ContentDisposition = ContentDisposition("attachment", name + ".zip");
    using var zip = new ZipArchive(ctx.Response.Body, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
    foreach (var (item, file) in files)
    {
        ctx.RequestAborted.ThrowIfCancellationRequested();
        var entry = zip.CreateEntry(prefix.Length == 0 ? item.RelativePath : item.RelativePath[(prefix.Length + 1)..], CompressionLevel.Fastest);
        entry.LastWriteTime = file.LastWriteTime;
        await using var source = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, true);
        await using var target = entry.Open();
        await source.CopyToAsync(target, ctx.RequestAborted);
    }
});

// ---------- หน้าตั้งค่า (ผู้เขียนโปรแกรม) ----------

api.MapPost("/admin/login", (HttpContext ctx, AdminAuth auth, AdminLoginRequest body) =>
{
    var (result, session) = auth.Login(body.Password, ClientIp(ctx));
    return LoginResponse(result, () =>
    {
        ctx.Response.Cookies.Append(AdminCookie, session!, CookieFor(AdminAuth.SessionLifetime, ctx));
        return Results.Json(new { ok = true });
    }, "ยังไม่ได้ตั้ง ADMIN_PASSWORD (อย่างน้อย 8 ตัวอักษร) ในการตั้งค่า container");
});

api.MapPost("/admin/logout", (HttpContext ctx, AdminAuth auth) =>
{
    auth.Logout(ctx.Request.Cookies[AdminCookie]);
    ctx.Response.Cookies.Delete(AdminCookie, new CookieOptions { Path = "/" });
    return Results.Json(new { ok = true });
});

api.MapGet("/admin/settings", (HttpContext ctx, SettingsStore settings, AppOptions o, LibraryState state) =>
{
    if (!IsAdmin(ctx)) return NotAdmin();
    var s = settings.Load();
    return Results.Json(new { o.SharePath, SharePathDisplay = o.ShareDisplay, s.RootFolder, FolderPath = state.DisplayPath, s.ViewerUser, Scan = ScanInfo(state) });
});

// รายการโฟลเดอร์ใน share สำหรับเลือกโฟลเดอร์กลาง
api.MapGet("/admin/folders", (HttpContext ctx, LibraryState state, string? path) =>
{
    if (!IsAdmin(ctx)) return NotAdmin();
    try
    {
        var rel = (path ?? "").Trim('/');
        var folders = state.Share.List(rel).Where(i => i.IsFolder).Select(i => new { i.Name, Path = i.RelativePath });
        return Results.Json(new { Path = rel, Parent = rel.Contains('/') ? rel[..rel.LastIndexOf('/')] : "", Folders = folders });
    }
    catch (ShareException ex)
    {
        return LibraryError(ex);
    }
});

api.MapPost("/admin/folder", async (HttpContext ctx, SettingsStore settings, LibraryState state, FolderRequest body) =>
{
    if (!IsAdmin(ctx)) return NotAdmin();
    var rel = (body.Path ?? "").Replace('\\', '/').Trim('/');
    try
    {
        if (rel.Length == 0 || !Directory.Exists(state.Share.Resolve(rel)))
            return Results.Json(new { error = "เลือกโฟลเดอร์ไม่ได้" }, statusCode: 400);
    }
    catch (ShareException)
    {
        return Results.Json(new { error = "เลือกโฟลเดอร์ไม่ได้" }, statusCode: 400);
    }
    settings.SetRootFolder(rel);
    await state.RescanAsync();
    return Results.Json(new { ok = true, FolderPath = state.DisplayPath, Scan = ScanInfo(state) });
});

api.MapPost("/admin/viewer", (HttpContext ctx, SettingsStore settings, ViewerRequest body) =>
{
    if (!IsAdmin(ctx)) return NotAdmin();
    try
    {
        var s = settings.SetViewerAccount(body.User ?? "", body.Password ?? "");
        return Results.Json(new { ok = true, s.ViewerUser });
    }
    catch (ArgumentException ex)
    {
        return Results.Json(new { error = ex.Message }, statusCode: 400);
    }
});

app.MapGet("/healthz", (LibraryState state) =>
    state.Share.IsAvailable ? Results.Text("ok") : Results.Text("share not mounted", statusCode: 503));
app.MapFallbackToFile("index.html", staticOptions);

app.Run();

static string ContentDisposition(string kind, string fileName)
{
    var ascii = new string(fileName.Select(c => c is >= ' ' and < (char)127 and not '"' and not '\\' ? c : '_').ToArray());
    return $"{kind}; filename=\"{ascii}\"; filename*=UTF-8''{Uri.EscapeDataString(fileName)}";
}

public sealed record AppOptions(string SharePath, string ShareDisplay, string DefaultFolder, string ConfigDir,
    string AuthorEmail, string AdminPassword, int ScanMinutes)
{
    public static AppOptions From(IConfiguration c) => new(
        c["SHARE_ROOT"] ?? "/share",
        c["SHARE_DISPLAY"] ?? @"\\192.168.0.26\control-ds",
        c["DEFAULT_FOLDER"] ?? "3 CONTROL DRAWINGS",
        c["CONFIG_DIR"] ?? "/config",
        c["AUTHOR_EMAIL"] ?? "premwit@daihen.co.th",
        c["ADMIN_PASSWORD"] ?? "",
        int.TryParse(c["SCAN_MINUTES"], out var m) && m > 0 ? m : 10);
}

/// <summary>โฟลเดอร์กลางที่เลือกไว้ + ผลการสแกนล่าสุด</summary>
public sealed class LibraryState(AppOptions options, SettingsStore settings)
{
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private volatile LibraryIndex _index = LibraryIndex.Empty;
    private CachedLibrary? _cached;

    /// <summary>ทั้ง share (ใช้ตอนเลือกโฟลเดอร์กลางเท่านั้น)</summary>
    public Library Share { get; } = new(options.SharePath, options.ShareDisplay);

    public Library? Library
    {
        get
        {
            var folder = settings.Load().RootFolder;
            if (string.IsNullOrEmpty(folder)) return null;
            var cached = _cached;
            if (cached?.Folder == folder) return cached.Library;
            Library? lib;
            try
            {
                lib = new Library(Share.Resolve(folder), folder.Split('/')[^1]);
            }
            catch (ShareException)
            {
                lib = null;
            }
            _cached = new CachedLibrary(folder, lib);
            return lib;
        }
    }

    public string? DisplayPath => settings.Load().RootFolder is { Length: > 0 } f
        ? options.ShareDisplay.TrimEnd('\\') + "\\" + f.Replace('/', '\\')
        : null;

    public LibraryIndex Index => _index;
    public bool IsScanning => _scanLock.CurrentCount == 0;

    public async Task RescanAsync(CancellationToken ct = default)
    {
        await _scanLock.WaitAsync(ct);
        try
        {
            var lib = Library;
            _index = lib is { IsAvailable: true }
                ? await Task.Run(() => LibraryIndex.Scan(lib, DateTime.UtcNow, ct), ct)
                : LibraryIndex.Empty;
        }
        finally
        {
            _scanLock.Release();
        }
    }
}

/// <summary>สแกนตอนเริ่มทำงาน และทุก SCAN_MINUTES นาที</summary>
public sealed class PeriodicScan(LibraryState state, AppOptions options, ILogger<PeriodicScan> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.ScanMinutes));
        do
        {
            try
            {
                await state.RescanAsync(stoppingToken);
                log.LogInformation("สแกนแล้ว: {Files} ไฟล์, {Folders} โฟลเดอร์", state.Index.FileCount, state.Index.FolderCount);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "สแกนไม่สำเร็จ");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

internal sealed record CachedLibrary(string Folder, Library? Library);
public sealed record LoginRequest(string? User, string? Password);
public sealed record AdminLoginRequest(string? Password);
public sealed record FolderRequest(string? Path);
public sealed record ViewerRequest(string? User, string? Password);

public partial class Program;
