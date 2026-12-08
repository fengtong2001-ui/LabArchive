using System.Diagnostics;
using LabArchive.App.Models;
using LabArchive.Core;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LabArchive.App;

public sealed partial class MainWindow : Window
{
    private const string Repository = "fengtong2001-ui/LabArchive";

    private readonly AppSettings _settings = SettingsStore.Load();
    private readonly DispatcherQueueTimer _searchTimer;
    private readonly KindOption[] _kindOptions;
    private readonly SortOption[] _sortOptions;

    private FolderSnapshot? _snapshot;
    private string _root = "";
    private string _folder = "";
    private bool _descendants = true;
    private EntryKind? _kind;
    private ArchiveSortOrder _sort = ArchiveSortOrder.Name;
    private string? _selectedPath;
    private CancellationTokenSource? _scan;
    private bool _suppressSelection;

    private EntryItem? _current;
    private bool _editing;
    private SourceStamp? _editStamp;
    private TextFile? _editText;
    private DelimitedTable? _editTable;
    private List<RowItem>? _editRows;

    public MainWindow()
    {
        InitializeComponent();

        _kindOptions = new[] { new KindOption("全部类型", null) }
            .Concat(Enum.GetValues<EntryKind>().Select(kind => new KindOption(FileTypes.KindName(kind), kind)))
            .ToArray();
        _sortOptions = new[]
        {
            new SortOption("按名称", ArchiveSortOrder.Name),
            new SortOption("按修改时间", ArchiveSortOrder.Newest),
        };

        KindBox.ItemsSource = _kindOptions;
        KindBox.SelectedIndex = 0;
        SortBox.ItemsSource = _sortOptions;
        SortBox.SelectedIndex = 0;
        VersionText.Text = $"版本 {AppInfo.Version}";
        PreviewImage.ImageFailed += OnImageFailed;

        _searchTimer = DispatcherQueue.CreateTimer();
        _searchTimer.Interval = TimeSpan.FromMilliseconds(220);
        _searchTimer.IsRepeating = false;
        _searchTimer.Tick += (_, _) => Reload();

        RootGrid.Loaded += OnRootLoaded;
        Closed += (_, _) => SettingsStore.Save(_settings);
        ResizeWindow(1600, 900);
    }

    private void ResizeWindow(int width, int height)
    {
        WindowId id = Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this));
        AppWindow.GetFromWindowId(id)?.Resize(new SizeInt32(width, height));
    }

    private async void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= OnRootLoaded;
        try
        {
            await ShowReleaseNotesOnceAsync();
            if (_settings.Root.Length != 0 && Directory.Exists(_settings.Root))
                await LoadAsync(_settings.Root, null, null);
            if (_settings.AutoCheckUpdates &&
                _settings.LastCheckDay != DateTime.Now.ToString("yyyy-MM-dd"))
            {
                await CheckForUpdatesAsync(automatic: true);
            }
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
        }
    }

    private async void OnOpenClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        StorageFolder? folder = await picker.PickSingleFolderAsync();
        if (folder is null) return;
        await LoadAsync(folder.Path, null, null);
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        if (_snapshot is null) return;
        await LoadAsync(_root, _folder, _selectedPath);
    }

    /// <summary>Scans <paramref name="path"/> and rebuilds the tree, the list and the status line.</summary>
    private async Task LoadAsync(string path, string? keepFolder, string? keepSelection)
    {
        _scan?.Cancel();
        var scan = new CancellationTokenSource();
        _scan = scan;
        SetBusy(true, "正在扫描…");
        try
        {
            FolderSnapshot snapshot = await Task.Run(() => FolderArchive.Index(path, scan.Token), scan.Token);
            _snapshot = snapshot;
            _root = snapshot.Tree.Path;
            RootText.Text = _root;
            Title = $"实验档案 — {Path.GetFileName(_root.TrimEnd(Path.DirectorySeparatorChar))}";
            _folder = snapshot.RestoredFolder(_root, keepFolder ?? "");
            _selectedPath = keepSelection;
            _settings.Root = _root;
            SettingsStore.Save(_settings);
            BuildTree();
            Reload();
        }
        catch (OperationCanceledException)
        {
            // A newer scan took over.
        }
        catch (Exception error) when (error is ReadIssueException or IOException or UnauthorizedAccessException)
        {
            await ShowMessageAsync("无法打开档案", error.Message);
        }
        finally
        {
            if (ReferenceEquals(_scan, scan)) SetBusy(false, "");
        }
    }

    private void SetBusy(bool busy, string status)
    {
        BusyRing.IsActive = busy;
        OpenButton.IsEnabled = !busy;
        RefreshButton.IsEnabled = !busy && _snapshot is not null;
        if (status.Length != 0) StatusText.Text = status;
    }

    private void BuildTree()
    {
        FolderTree.RootNodes.Clear();
        if (_snapshot is null) return;
        FolderTree.RootNodes.Add(MakeNode(_snapshot.Tree, 0));
    }

    private static TreeViewNode MakeNode(FolderNode node, int depth)
    {
        string name = node.Name.Length == 0 ? node.Path : node.Name;
        var treeNode = new TreeViewNode
        {
            Content = new FolderChoice(name, node.Path),
            IsExpanded = depth == 0,
        };
        if (node.Children is not null)
            foreach (FolderNode child in node.Children)
                treeNode.Children.Add(MakeNode(child, depth + 1));
        return treeNode;
    }

    private void OnTreeInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        string? path = args.InvokedItem switch
        {
            TreeViewNode node => (node.Content as FolderChoice)?.Path,
            FolderChoice choice => choice.Path,
            _ => null,
        };
        if (path is null || _snapshot is null) return;
        _folder = path;
        Reload();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void OnKindChanged(object sender, SelectionChangedEventArgs e)
    {
        _kind = (KindBox.SelectedItem as KindOption)?.Kind;
        Reload();
    }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        _sort = (SortBox.SelectedItem as SortOption)?.Order ?? ArchiveSortOrder.Name;
        Reload();
    }

    private void OnDescendantsClick(object sender, RoutedEventArgs e)
    {
        _descendants = DescendantsToggle.IsChecked == true;
        Reload();
    }

    private void Reload()
    {
        if (_snapshot is null) return;

        var rows = new List<ListRow>();
        int total = 0;
        foreach ((string folder, IReadOnlyList<Entry> entries) in
                 _snapshot.MatchingSections(_folder, _descendants, SearchBox.Text, _kind))
        {
            var items = new List<EntryItem>(entries.Count);
            foreach (Entry entry in ArchiveOrdering.Sort(entries, _sort))
                items.Add(new EntryItem(entry));
            if (items.Count == 0) continue;
            total += items.Count;

            string relative = ArchivePath.Relative(folder, _root);
            rows.Add(ListRow.Header(relative.Length == 0 ? "（根目录）" : relative, $"{items.Count} 个文件"));
            foreach (EntryItem item in items) rows.Add(ListRow.File(item));
        }

        ListRow? match = null;
        if (_selectedPath is not null)
            match = rows.FirstOrDefault(row =>
                !row.IsHeader && string.Equals(row.Path, _selectedPath, ArchivePath.Comparison));

        _suppressSelection = true;
        try
        {
            EntryList.ItemsSource = rows;
            EntryList.SelectedItem = match;
        }
        finally
        {
            _suppressSelection = false;
        }

        // An edit in progress owns the preview; a list refresh must not throw the draft away.
        if (!_editing)
        {
            if (match?.Entry is null) ClearPreview();
            else ShowPreview(match.Entry);
        }

        string title = ArchivePath.Relative(_folder, _root);
        ListTitle.Text = title.Length == 0 ? "全部文件" : title;
        UpdateStatus(total);
    }

    private void UpdateStatus(int shown)
    {
        if (_snapshot is null)
        {
            StatusText.Text = "未打开档案";
            return;
        }
        string text = $"显示 {shown} 个文件";
        if (_snapshot.Blocked > 0) text += $" · {_snapshot.Blocked} 处无法读取，已跳过";
        if (_snapshot.Capped) text += " · 文件过多，结果已截断";
        StatusText.Text = text;
    }

    private async void OnEntrySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;
        if (EntryList.SelectedItem is not ListRow row) return;

        // A folder heading is not selectable; put the previous file back.
        if (row.IsHeader || row.Entry is null)
        {
            _suppressSelection = true;
            EntryList.SelectedItem = _current is null ? null : FindRow(_current.Path);
            _suppressSelection = false;
            return;
        }

        EntryItem item = row.Entry;
        if (_editing && _current is not null &&
            !string.Equals(item.Path, _current.Path, ArchivePath.Comparison))
        {
            bool abandon = await ConfirmAsync(
                "放弃编辑？",
                "当前文件有未保存的改动。切换到其他文件会丢弃这些改动。");
            if (!abandon)
            {
                _suppressSelection = true;
                EntryList.SelectedItem = FindRow(_current.Path);
                _suppressSelection = false;
                return;
            }
        }

        _selectedPath = item.Path;
        ShowPreview(item);
    }

    private ListRow? FindRow(string path)
    {
        if (EntryList.ItemsSource is not IEnumerable<ListRow> rows) return null;
        return rows.FirstOrDefault(row =>
            !row.IsHeader && string.Equals(row.Path, path, ArchivePath.Comparison));
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "好",
        };
        await dialog.ShowAsync();
    }

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "放弃改动",
            CloseButtonText = "继续编辑",
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
