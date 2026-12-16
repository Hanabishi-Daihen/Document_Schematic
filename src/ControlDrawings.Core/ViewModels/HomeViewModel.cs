using System.Collections.ObjectModel;
using System.Windows.Input;

namespace ControlDrawings.Core.ViewModels;

public sealed class SeriesCard : ObservableObject
{
    private int? _projectCount;

    public SeriesCard(FsItem folder)
    {
        Folder = folder;
        Code = Naming.SeriesCode(folder.Name);
    }

    public FsItem Folder { get; }
    public string Code { get; }
    public string FolderName => Folder.Name;
    public DateTime Modified => Folder.Modified;

    public int? ProjectCount
    {
        get => _projectCount;
        set { if (Set(ref _projectCount, value)) OnPropertyChanged(nameof(ProjectCountText)); }
    }

    public string ProjectCountText => ProjectCount is { } n ? $"{n} โปรเจกต์" : "กำลังนับ…";
}

public sealed class HomeViewModel : ObservableObject
{
    private readonly IShareAccess _share;
    private readonly RecentFilesStore _recentStore;
    private readonly ShareLocation _location;
    private readonly MainViewModel _main;
    private bool _isLoading;
    private string _error = "";

    public HomeViewModel(IShareAccess share, RecentFilesStore recentStore, ShareLocation location, MainViewModel main)
    {
        _share = share;
        _recentStore = recentStore;
        _location = location;
        _main = main;
        OpenSeriesCommand = new AsyncCommand(p => p is SeriesCard s ? main.OpenFolderAsync(s.Folder.FullPath) : Task.CompletedTask);
        OpenRecentCommand = new AsyncCommand(p => p is RecentFile r ? main.OpenFolderAsync(r.FolderPath, r.FullPath) : Task.CompletedTask);
        BrowseAllCommand = new AsyncCommand(() => main.OpenFolderAsync(location.DocumentsRoot));
        ReloadCommand = new AsyncCommand(LoadAsync);
    }

    public ObservableCollection<SeriesCard> Series { get; } = [];
    public ObservableCollection<RecentFile> Recent { get; } = [];

    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }
    public string Error { get => _error; private set => Set(ref _error, value); }
    public bool HasRecent => Recent.Count > 0;

    public ICommand OpenSeriesCommand { get; }
    public ICommand OpenRecentCommand { get; }
    public ICommand BrowseAllCommand { get; }
    public ICommand ReloadCommand { get; }

    public async Task LoadAsync()
    {
        IsLoading = true;
        Error = "";
        Series.Clear();
        ReloadRecent();
        try
        {
            var top = await _share.ListAsync(_location.DocumentsRoot);
            foreach (var folder in top.Where(i => i.IsFolder))
                Series.Add(new SeriesCard(folder));
        }
        catch (ShareException ex)
        {
            Error = ex.Message;
            return;
        }
        finally
        {
            IsLoading = false;
        }

        // นับโปรเจกต์ทีละกลุ่ม ไม่ให้หน้าแรกรอ
        foreach (var card in Series.ToList())
        {
            try
            {
                card.ProjectCount = (await _share.ListAsync(card.Folder.FullPath)).Count(i => i.IsFolder);
            }
            catch (ShareException)
            {
                card.ProjectCount = 0;
            }
        }
    }

    public void ReloadRecent()
    {
        Recent.Clear();
        foreach (var r in _recentStore.Load()) Recent.Add(r);
        OnPropertyChanged(nameof(HasRecent));
    }
}
