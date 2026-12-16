using System.Collections.ObjectModel;
using System.Windows.Input;

namespace ControlDrawings.Core.ViewModels;

public sealed record Crumb(string Name, string Path);

public enum PreviewState { None, Loading, Ready, NotSupported, Error }

/// <summary>ดูโฟลเดอร์/ไฟล์ในโฟลเดอร์กลาง — มีแค่ดูและดาวน์โหลด ไม่มีคำสั่งลบหรือแก้ไข</summary>
public sealed class BrowserViewModel : ObservableObject
{
    private readonly IShareAccess _share;
    private readonly PreviewCache _cache;
    private readonly RecentFilesStore _recent;
    private readonly ShareLocation _location;
    private readonly IUiServices _ui;
    private readonly Func<DateTime> _now;
    private readonly Action<string> _notify;
    private List<FsItem> _allItems = [];
    private string _currentPath;
    private string _filter = "";
    private FsItem? _selected;
    private bool _isLoading;
    private string _error = "";
    private PreviewState _previewState;
    private string? _previewPath;
    private string _previewMessage = "";
    private double _previewProgress;
    private bool _isTransferring;
    private double _transferProgress;
    private string _transferText = "";
    private CancellationTokenSource? _previewCts;
    private CancellationTokenSource? _transferCts;

    public BrowserViewModel(IShareAccess share, PreviewCache cache, RecentFilesStore recent, ShareLocation location,
        IUiServices ui, Func<DateTime> now, Action<string> notify)
    {
        _share = share;
        _cache = cache;
        _recent = recent;
        _location = location;
        _ui = ui;
        _now = now;
        _notify = notify;
        _currentPath = location.DocumentsRoot;

        NavigateCommand = new AsyncCommand(p => p is string path ? NavigateAsync(path) : Task.CompletedTask);
        OpenItemCommand = new AsyncCommand(p => p is FsItem item ? OpenItemAsync(item) : Task.CompletedTask);
        UpCommand = new AsyncCommand(UpAsync, () => CanGoUp);
        RefreshCommand = new AsyncCommand(() => NavigateAsync(CurrentPath, Selected?.FullPath));
        DownloadCommand = new AsyncCommand(p => DownloadAsync(p as FsItem ?? Selected), p => !IsTransferring && (p as FsItem ?? Selected) is { IsFolder: false });
        DownloadFolderCommand = new AsyncCommand(p => DownloadFolderAsync(p as FsItem), _ => !IsTransferring);
        OpenExternalCommand = new AsyncCommand(OpenExternalAsync, () => Selected is { IsFolder: false });
        CancelTransferCommand = new RelayCommand(() => _transferCts?.Cancel(), () => IsTransferring);
    }

    public string RootPath => _location.DocumentsRoot;

    public string CurrentPath { get => _currentPath; private set => Set(ref _currentPath, value); }

    public string CurrentName => Breadcrumbs.Count > 0 ? Breadcrumbs[^1].Name : _location.DocumentsFolder;

    public ObservableCollection<Crumb> Breadcrumbs { get; } = [];
    public ObservableCollection<FsItem> Items { get; } = [];

    public string Filter
    {
        get => _filter;
        set { if (Set(ref _filter, value)) ApplyFilter(); }
    }

    public FsItem? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            ((AsyncCommand)DownloadCommand).RaiseCanExecuteChanged();
            ((AsyncCommand)OpenExternalCommand).RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(SelectedInfo));
            _ = PreviewAsync(value);
        }
    }

    public string SelectedInfo => Selected is { IsFolder: false } f
        ? $"{f.Extension} · {Naming.FormatSize(f.Size)} · แก้ไขล่าสุด {f.Modified:d MMM yyyy HH:mm}"
        : "";

    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }
    public string Error { get => _error; private set => Set(ref _error, value); }
    public bool IsEmpty => !IsLoading && Error.Length == 0 && Items.Count == 0;
    public string Summary => $"{_allItems.Count(i => i.IsFolder)} โฟลเดอร์ · {_allItems.Count(i => !i.IsFolder)} ไฟล์";

    public PreviewState PreviewState { get => _previewState; private set => Set(ref _previewState, value); }
    public string? PreviewPath { get => _previewPath; private set => Set(ref _previewPath, value); }
    public string PreviewMessage { get => _previewMessage; private set => Set(ref _previewMessage, value); }
    public double PreviewProgress { get => _previewProgress; private set => Set(ref _previewProgress, value); }

    public bool IsTransferring
    {
        get => _isTransferring;
        private set
        {
            if (!Set(ref _isTransferring, value)) return;
            ((AsyncCommand)DownloadCommand).RaiseCanExecuteChanged();
            ((AsyncCommand)DownloadFolderCommand).RaiseCanExecuteChanged();
            ((RelayCommand)CancelTransferCommand).RaiseCanExecuteChanged();
        }
    }

    public double TransferProgress { get => _transferProgress; private set => Set(ref _transferProgress, value); }
    public string TransferText { get => _transferText; private set => Set(ref _transferText, value); }

    public bool CanGoUp => !SamePath(CurrentPath, RootPath);

    public ICommand NavigateCommand { get; }
    public ICommand OpenItemCommand { get; }
    public ICommand UpCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand DownloadCommand { get; }
    public ICommand DownloadFolderCommand { get; }
    public ICommand OpenExternalCommand { get; }
    public ICommand CancelTransferCommand { get; }

    public async Task NavigateAsync(string path, string? selectFullPath = null)
    {
        if (!IsInsideRoot(path)) path = RootPath;
        CurrentPath = path;
        _filter = "";
        OnPropertyChanged(nameof(Filter));
        BuildBreadcrumbs();
        ((AsyncCommand)UpCommand).RaiseCanExecuteChanged();
        Selected = null;
        IsLoading = true;
        Error = "";
        _allItems = [];
        ApplyFilter();
        try
        {
            var items = await _share.ListAsync(path);
            if (!SamePath(CurrentPath, path)) return; // ผู้ใช้กดไปที่อื่นแล้ว
            _allItems = items.ToList();
        }
        catch (ShareException ex)
        {
            Error = ex.Message;
        }
        finally
        {
            IsLoading = false;
            ApplyFilter();
            OnPropertyChanged(nameof(Summary));
        }
        if (selectFullPath is not null)
            Selected = _allItems.FirstOrDefault(i => SamePath(i.FullPath, selectFullPath));
    }

    public Task OpenItemAsync(FsItem item)
    {
        if (item.IsFolder) return NavigateAsync(item.FullPath);
        Selected = item;
        return Task.CompletedTask;
    }

    private Task UpAsync() =>
        CanGoUp ? NavigateAsync(Path.GetDirectoryName(CurrentPath.TrimEnd('\\', '/')) ?? RootPath) : Task.CompletedTask;

    private async Task PreviewAsync(FsItem? item)
    {
        _previewCts?.Cancel();
        PreviewPath = null;
        PreviewProgress = 0;
        if (item is null || item.IsFolder)
        {
            PreviewState = PreviewState.None;
            PreviewMessage = "";
            return;
        }
        if (!item.CanPreview)
        {
            PreviewState = PreviewState.NotSupported;
            PreviewMessage = $"ไฟล์ {item.Extension} ดูตัวอย่างในโปรแกรมไม่ได้ — กด \"เปิดด้วยโปรแกรมในเครื่อง\" หรือ \"ดาวน์โหลด\"";
            return;
        }

        var cts = _previewCts = new CancellationTokenSource();
        PreviewState = PreviewState.Loading;
        PreviewMessage = "กำลังโหลดเอกสาร…";
        try
        {
            var local = await _cache.GetLocalCopyAsync(item, new Progress<double>(p => PreviewProgress = p), cts.Token);
            if (cts.IsCancellationRequested) return;
            PreviewPath = local;
            PreviewState = PreviewState.Ready;
            PreviewMessage = "";
            _recent.Add(item, CurrentPath, _now());
        }
        catch (OperationCanceledException)
        {
            // เลือกไฟล์อื่นแล้ว
        }
        catch (ShareException ex)
        {
            if (cts.IsCancellationRequested) return;
            PreviewState = PreviewState.Error;
            PreviewMessage = ex.Message;
        }
    }

    private async Task OpenExternalAsync()
    {
        if (Selected is not { IsFolder: false } item) return;
        try
        {
            string? local = null;
            if (!await RunTransferAsync($"กำลังเปิด {item.Name}",
                    async (p, ct) => local = await _cache.GetLocalCopyAsync(item, p, ct)) || local is null)
                return;
            _recent.Add(item, CurrentPath, _now());
            _ui.OpenWithDefaultApp(local);
        }
        catch (ShareException ex)
        {
            _ui.ShowMessage(ex.Message);
        }
    }

    public async Task DownloadAsync(FsItem? item)
    {
        if (item is null || item.IsFolder) return;
        var destination = _ui.PickSaveFile(item.Name);
        if (destination is null) return;
        try
        {
            if (await RunTransferAsync($"กำลังดาวน์โหลด {item.Name}",
                    (p, ct) => _share.CopyToLocalAsync(item.FullPath, destination, p, ct)))
                _notify($"ดาวน์โหลดแล้ว: {destination}");
        }
        catch (ShareException ex)
        {
            _ui.ShowMessage("ดาวน์โหลดไม่สำเร็จ: " + ex.Message);
        }
    }

    /// <summary>ดาวน์โหลดทั้งโฟลเดอร์ (รวมโฟลเดอร์ย่อย) — ค่าเริ่มต้นคือโฟลเดอร์ที่เปิดอยู่</summary>
    public async Task DownloadFolderAsync(FsItem? folder)
    {
        var sourcePath = folder?.FullPath ?? CurrentPath;
        var sourceName = folder?.Name ?? CurrentName;
        var target = _ui.PickFolder();
        if (target is null) return;
        var destinationRoot = LocalFiles.UniquePath(target, sourceName);
        var count = 0;
        try
        {
            var ok = await RunTransferAsync($"กำลังดาวน์โหลดโฟลเดอร์ {sourceName}", async (progress, ct) =>
            {
                var files = new List<(FsItem File, string Destination)>();
                await CollectFilesAsync(sourcePath, destinationRoot, files, ct);
                Directory.CreateDirectory(destinationRoot);
                var total = files.Sum(f => Math.Max(1, f.File.Size));
                long done = 0;
                foreach (var (file, destination) in files)
                {
                    var size = Math.Max(1, file.Size);
                    var start = done;
                    await _share.CopyToLocalAsync(file.FullPath, destination,
                        new Progress<double>(p => progress.Report((start + p * size) / total)), ct);
                    done += size;
                }
                count = files.Count;
            });
            if (ok) _notify($"ดาวน์โหลด {count} ไฟล์แล้ว: {destinationRoot}");
        }
        catch (ShareException ex)
        {
            _ui.ShowMessage("ดาวน์โหลดไม่สำเร็จ: " + ex.Message);
        }
    }

    private async Task CollectFilesAsync(string folder, string destination, List<(FsItem File, string Destination)> files,
        CancellationToken ct)
    {
        foreach (var item in await _share.ListAsync(folder, ct))
        {
            var target = Path.Combine(destination, item.Name);
            if (item.IsFolder) await CollectFilesAsync(item.FullPath, target, files, ct);
            else files.Add((item, target));
        }
    }

    /// <returns>false ถ้าผู้ใช้กดยกเลิก</returns>
    private async Task<bool> RunTransferAsync(string text, Func<IProgress<double>, CancellationToken, Task> work)
    {
        using var cts = _transferCts = new CancellationTokenSource();
        IsTransferring = true;
        TransferText = text;
        TransferProgress = 0;
        try
        {
            await work(new Progress<double>(p => TransferProgress = p), cts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            _notify("ยกเลิกแล้ว");
            return false;
        }
        finally
        {
            _transferCts = null;
            IsTransferring = false;
            TransferText = "";
        }
    }

    private void ApplyFilter()
    {
        var f = Filter.Trim();
        Items.Clear();
        foreach (var item in _allItems.Where(i => f.Length == 0 || i.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
            Items.Add(item);
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void BuildBreadcrumbs()
    {
        Breadcrumbs.Clear();
        Breadcrumbs.Add(new Crumb(_location.DocumentsFolder, RootPath));
        var relative = Path.GetRelativePath(RootPath, CurrentPath);
        if (relative != ".")
        {
            var path = RootPath;
            foreach (var part in relative.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                path = Path.Combine(path, part);
                Breadcrumbs.Add(new Crumb(part, path));
            }
        }
        OnPropertyChanged(nameof(CurrentName));
        OnPropertyChanged(nameof(CanGoUp));
    }

    private bool IsInsideRoot(string path)
    {
        var relative = Path.GetRelativePath(RootPath, path);
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
