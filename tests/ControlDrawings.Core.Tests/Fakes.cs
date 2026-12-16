using ControlDrawings.Core;
using ControlDrawings.Core.ViewModels;

namespace ControlDrawings.Core.Tests;

/// <summary>โฟลเดอร์ชั่วคราวที่ทำหน้าที่เป็น QNAP + โฟลเดอร์ของโปรแกรมในเครื่อง</summary>
public sealed class TestEnv : IDisposable
{
    public TestEnv()
    {
        Root = Path.Combine(Path.GetTempPath(), "cd-tests-" + Guid.NewGuid().ToString("N"));
        ShareRoot = Path.Combine(Root, "share");
        Location = new ShareLocation(ShareRoot, "3 CONTROL DRAWINGS");
        Directory.CreateDirectory(Location.DocumentsRoot);
        Paths = new AppPaths(Path.Combine(Root, "machine"), Path.Combine(Root, "user"));
        Downloads = Path.Combine(Root, "downloads");
        Directory.CreateDirectory(Downloads);
        new SettingsStore(Paths).Save(new AppSettings { ShareRoot = ShareRoot });
    }

    public string Root { get; }
    public string ShareRoot { get; }
    public string Downloads { get; }
    public ShareLocation Location { get; }
    public AppPaths Paths { get; }
    public FakeCredentialStore Credentials { get; } = new();
    public FakeContextFactory Contexts { get; } = new();
    public FakeCleaner Cleaner { get; } = new();
    public FakeOutsideProbe Outside { get; } = new();
    public FakeHostProbe Host { get; } = new();
    public FakeUi Ui { get; } = new();
    public DateTime Now { get; set; } = new(2026, 12, 16, 9, 0, 0);

    public string Docs(params string[] parts) => Path.Combine([Location.DocumentsRoot, .. parts]);

    public string AddFile(string relative, string content = "x", DateTime? modified = null)
    {
        var path = Docs(relative.Split('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTime(path, modified ?? new DateTime(2026, 12, 1, 10, 0, 0));
        return path;
    }

    public AppServices Services() => new(Paths, new SettingsStore(Paths), Credentials, Contexts, Cleaner, Outside, Host,
        new FakeSystem(), Ui, () => Now);

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(Root, true);
    }
}

public sealed class FakeCredentialStore : ICredentialStore
{
    public ShareCredential? Stored { get; set; }
    public ShareCredential? Load() => Stored;
    public void Save(ShareCredential credential) => Stored = credential;
    public void Delete() => Stored = null;
}

/// <summary>รหัสที่ถูกต้องคือ Password = "right"; ShareErrorKind ใดๆ จำลองปัญหาเครือข่ายได้</summary>
public sealed class FakeContextFactory : INetworkContextFactory
{
    public string ValidPassword { get; set; } = "right";
    public ShareErrorKind? FailWith { get; set; }
    public int Created { get; private set; }
    public int Disposed { get; private set; }

    public INetworkContext Create(ShareCredential credential, ShareLocation location)
    {
        Created++;
        return new Context(this, credential.Password == ValidPassword ? FailWith : ShareErrorKind.LogonFailed);
    }

    private sealed class Context(FakeContextFactory owner, ShareErrorKind? fail) : INetworkContext
    {
        public T Run<T>(Func<T> action)
        {
            if (fail is { } kind) throw new ShareException(kind, ShareErrors.Describe(kind));
            return action();
        }

        public void Dispose() => owner.Disposed++;
    }
}

public sealed class FakeCleaner : IWindowsConnectionCleaner
{
    public List<string> Hosts { get; } = [];
    public IReadOnlyList<string> Result { get; set; } = [];

    public IReadOnlyList<string> RemoveSavedConnections(string host)
    {
        Hosts.Add(host);
        return Result;
    }
}

public sealed class FakeOutsideProbe : IOutsideAccessProbe
{
    public bool CanOpen { get; set; }
    public bool CanOpenWithoutApp(string path) => CanOpen;
}

public sealed class FakeHostProbe : IHostProbe
{
    public bool Reachable { get; set; } = true;
    public Task<bool> CanReachAsync(string host, CancellationToken ct) => Task.FromResult(Reachable);
}

public sealed class FakeSystem : ISystemInfo
{
    public MachineInfo Machine { get; } = new("PC-ENG-014", "somchai");
}

public sealed class FakeUi : IUiServices
{
    public string? SaveFileAnswer { get; set; }
    public string? FolderAnswer { get; set; }
    public List<string> Opened { get; } = [];
    public List<Uri> Uris { get; } = [];
    public List<string> Messages { get; } = [];

    public string? PickSaveFile(string suggestedName) => SaveFileAnswer;
    public string? PickFolder() => FolderAnswer;
    public void OpenWithDefaultApp(string localPath) => Opened.Add(localPath);
    public void OpenUri(Uri uri) => Uris.Add(uri);
    public void ShowMessage(string message) => Messages.Add(message);
}

public sealed class PassThroughContext : INetworkContext
{
    public T Run<T>(Func<T> action) => action();
    public void Dispose() { }
}

/// <summary>นับจำนวนครั้งที่คัดลอกไฟล์จากเซิร์ฟเวอร์</summary>
public sealed class CountingShare(IShareAccess inner) : IShareAccess
{
    public int Copies { get; private set; }

    public Task<IReadOnlyList<FsItem>> ListAsync(string folder, CancellationToken ct = default) => inner.ListAsync(folder, ct);

    public Task CopyToLocalAsync(string sourcePath, string destinationPath, IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        Copies++;
        return inner.CopyToLocalAsync(sourcePath, destinationPath, progress, ct);
    }
}
