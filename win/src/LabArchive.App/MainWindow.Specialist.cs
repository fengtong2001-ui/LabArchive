using System.Diagnostics;
using System.Globalization;
using System.Text;
using LabArchive.App.Models;
using LabArchive.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LabArchive.App;

public sealed partial class MainWindow
{
    private const string SpecialistSpoolBase = "LabArchive-ImageJ-Spool";

    private PrismBook? _specialistBook;
    private string? _specialistSource;
    private SourceStamp? _specialistStamp;
    private string? _specialistSheetId;
    private readonly Dictionary<string, List<RowItem>> _specialistDrafts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SpecialistImageJSession> _specialistImageJSessions = new(StringComparer.OrdinalIgnoreCase);
    private bool _specialistHandlersHooked;

    private sealed record SpecialistImageJSession(ImageJHandoffPlan Plan, string MacroPath);

    /// <summary>Entry point for the toolbar button named SpecialistButton (Click="OnSpecialistPreviewClick").</summary>
    private async void OnSpecialistPreviewClick(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        Activate();
        EnsureSpecialistHandlers();
        if (_specialistBook is not null && !string.Equals(_specialistSource, _current.Path, ArchivePath.Comparison))
        {
            // Selection changes already asked the user about unsaved edits before replacing _current.
            ResetEditState();
            ResetSpecialistState();
        }

        EntryItem item = _current;
        string extension = item.Entry.Extension;
        var choices = new List<string>();
        if (extension == "pzfx")
        {
            if (_editing && _specialistBook is not null)
            {
                choices.Add("保存数值改动到原文件");
                choices.Add("另存为 PZFX 副本…");
                choices.Add("放弃改动并重新预览");
            }
            else
            {
                choices.Add("预览 Prism 数据表");
                choices.Add("编辑 Prism 数值单元格");
                choices.Add("另存为 PZFX 副本…");
            }
            choices.Add("查看 ImageJ 测量暂存记录");
        }
        else if (extension == "fcs") choices.Add("查看 FCS 采集元数据");
        else if (extension == "wsp") choices.Add("查看 WSP 样本引用");
        else if (FileTypes.Image.Contains(extension))
        {
            choices.Add("用 ImageJ/Fiji 测量整图…");
            choices.Add("用 ImageJ/Fiji 测量 ROI…");
            choices.Add("检查并归档测量结果");
            choices.Add("查看测量暂存记录");
        }
        else
        {
            await ShowMessageAsync("专用功能", "当前文件没有可用的 Prism、FCS、WSP 或 ImageJ 功能。");
            return;
        }

        int choice = await ChooseSpecialistActionAsync("专用功能", item.Path, choices);
        if (choice < 0 || !ReferenceEquals(_current, item)) return;
        try
        {
            switch (extension)
            {
                case "pzfx" when choice == 0 && _editing:
                    await SaveSpecialistPrismAsync();
                    break;
                case "pzfx" when (choice == 0 && !_editing) || (choice == 1 && _editing):
                    ShowSpecialistPrism(editing: false);
                    break;
                case "pzfx" when choice == 1 && !_editing:
                    ShowSpecialistPrism(editing: true);
                    break;
                case "pzfx" when choice == 2 && _editing:
                    ResetEditState();
                    ResetSpecialistState();
                    ShowPreview(item);
                    break;
                case "pzfx" when choice == 2 && !_editing:
                    await CopySpecialistPrismAsync();
                    break;
                case "pzfx" when choice == 3 && _editing:
                    await ShowSpecialistRecoveryAsync();
                    break;
                case "pzfx":
                    await ShowSpecialistRecoveryAsync();
                    break;
                case "fcs":
                    AssaySummary fcs = AssayPreview.Fcs(item.Path);
                    await ShowAssaySummaryAsync(item.Path, fcs);
                    break;
                case "wsp":
                    AssaySummary wsp = AssayPreview.Workspace(item.Path, _root);
                    await ShowAssaySummaryAsync(item.Path, wsp);
                    break;
                default:
                    await ShowImageJActionAsync(item, choice);
                    break;
            }
        }
        catch (Exception error) when (error is ReadIssueException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            await ShowMessageAsync("专用功能未完成", error.Message);
        }
    }

    private void EnsureSpecialistHandlers()
    {
        if (_specialistHandlersHooked) return;
        _specialistHandlersHooked = true;
        // The existing XAML handlers run first. They are deliberate no-ops for this separate draft:
        // OnSaveClick requires _editStamp, and OnSheetChanged requires _workbook.
        SaveButton.Click += OnSpecialistPrismSaveClick;
        SheetBox.SelectionChanged += OnSpecialistPrismSheetChanged;
    }

    private async Task<int> ChooseSpecialistActionAsync(string title, string path, IReadOnlyList<string> actions)
    {
        int selected = -1;
        var panel = new StackPanel { Spacing = 8 };
        var location = new TextBlock { Text = path, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        panel.Children.Add(location);
        ContentDialog? dialog = null;
        for (int i = 0; i < actions.Count; i++)
        {
            int index = i;
            var button = new Button
            {
                Content = actions[i],
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Tag = i,
            };
            button.Click += (_, _) => { selected = index; dialog?.Hide(); };
            panel.Children.Add(button);
        }
        dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = title,
            Content = new ScrollViewer
            {
                MaxHeight = 440,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = panel,
            },
            CloseButtonText = "关闭",
        };
        await dialog.ShowAsync();
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() => completion.SetResult(selected));
        return await completion.Task;
    }

    private void ShowSpecialistPrism(bool editing)
    {
        if (_current is null) return;
        ResetEditState();
        ResetSpecialistState();
        (SourceStamp stamp, PrismBook book) = OriginalSave.OpenSnapshot(_current.Path, PrismBook.Load);
        _specialistStamp = stamp;
        _specialistBook = book;
        _specialistSource = _current.Path;
        if (editing && !book.CanWrite)
        {
            ResetSpecialistState();
            throw new ReadIssueException("这个 PZFX 没有可安全编辑的现有普通数值格。");
        }
        _editing = editing;
        EditButton.Content = editing ? "放弃编辑" : "编辑";
        EditButton.IsEnabled = false;
        // Route PZFX copies through PrismBook.Write; never let the generic copy discard drafts.
        SaveCopyButton.IsEnabled = false;
        SaveButton.IsEnabled = editing;
        OpenSpecialistPrismSheet(0, editing);
        NoticeText.Text = editing
            ? "仅可修改现有的普通数值格；表头、只读格和 PZFX 结构保持不变。保存会先建立备份并复核。"
            : "Prism 只读预览。数据表最多显示前 300 行、18 列；编辑保留原始数值文本。";
    }

    private void OnSpecialistPrismSheetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSheetSelection || _specialistBook is null || SheetBox.SelectedIndex < 0 ||
            SheetBox.SelectedIndex >= _specialistBook.Sheets.Count) return;
        OpenSpecialistPrismSheet(SheetBox.SelectedIndex, _editing);
    }

    private void OpenSpecialistPrismSheet(int index, bool editing)
    {
        PrismBook? book = _specialistBook;
        if (book is null || index < 0 || index >= book.Sheets.Count) return;
        PrismSheet sheet = book.Sheets[index];
        _specialistSheetId = sheet.Id;
        if (!_specialistDrafts.TryGetValue(sheet.Id, out List<RowItem>? rows))
        {
            int columns = sheet.Table.Count == 0 ? 0 : sheet.Table[0].Count;
            rows = new List<RowItem>(sheet.Table.Count + 1) { HeaderRow(columns) };
            for (int r = 0; r < sheet.Table.Count; r++)
            {
                var cells = new List<CellItem>(columns);
                for (int c = 0; c < columns; c++)
                {
                    string address = GridAddress.Column(c) + (r + 1);
                    string value = c < sheet.Table[r].Count ? sheet.Table[r][c] : "";
                    cells.Add(new CellItem(address, value)
                    {
                        Locked = !sheet.EditableCells.ContainsKey(address),
                        Bold = r == 0,
                    });
                }
                rows.Add(new RowItem(r, cells));
            }
            if (editing) _specialistDrafts[sheet.Id] = rows;
        }
        foreach (RowItem row in rows)
            foreach (CellItem cell in row.Cells)
                cell.ReadOnly = !editing || cell.IsHeader || cell.Locked;
        TableList.ItemsSource = rows;
        ShowPanel(Panel.Table);
        _suppressSheetSelection = true;
        SheetBox.ItemsSource = book.Sheets.Select(s => s.Name).ToArray();
        SheetBox.SelectedIndex = index;
        SheetBox.Visibility = book.Sheets.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _suppressSheetSelection = false;
        if (editing)
            NoticeText.Text = sheet.EditableCells.Count == 0
                ? "这张 Prism 数据表只读；可切换到其他数据表。"
                : "浅色数值格可编辑；只改数值或留空。未修改的单元格仍使用原始文本。";
    }

    private Dictionary<string, IReadOnlyDictionary<string, string>> SpecialistPrismChanges()
    {
        var changes = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        PrismBook? book = _specialistBook;
        if (book is null) return changes;
        foreach ((string sheetId, List<RowItem> rows) in _specialistDrafts)
        {
            var edits = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (RowItem row in rows)
            {
                if (row.IsHeader) continue;
                foreach (CellItem cell in row.Cells)
                    if (cell.Changed) edits[cell.Address] = cell.Value;
            }
            if (edits.Count > 0) changes[sheetId] = edits;
        }
        return changes;
    }

    private async void OnSpecialistPrismSaveClick(object sender, RoutedEventArgs e)
    {
        if (!_editing || _specialistBook is null) return;
        await SaveSpecialistPrismAsync();
    }

    private async Task SaveSpecialistPrismAsync()
    {
        if (_current is null || _specialistBook is null || _specialistStamp is null) return;
        string source = _current.Path;
        Dictionary<string, IReadOnlyDictionary<string, string>> changes = SpecialistPrismChanges();
        if (changes.Count == 0)
        {
            NoticeText.Text = "没有改动，原文件未变。";
            return;
        }
        byte[] payload = _specialistBook.Encode(changes);
        OriginalSave.Saved<PrismBook> saved = OriginalSave.Replace(source, _root, _specialistStamp.Value,
            write: path => File.WriteAllBytes(path, payload),
            verify: path => PrismBook.Load(path));
        string backup = saved.Backup;
        ResetEditState();
        ResetSpecialistState();
        await LoadAsync(_root, _folder, source);
        NoticeText.Text = $"Prism 原文件已保存并复核；备份：{backup}";
        await ShowMessageAsync("已保存", $"Prism 数值改动已写回原文件并通过 PrismBook.Load 复核。{Environment.NewLine}{Environment.NewLine}备份：{backup}");
    }

    private async Task CopySpecialistPrismAsync()
    {
        if (_current is null) return;
        PrismBook book = _specialistBook ?? PrismBook.Load(_current.Path);
        Dictionary<string, IReadOnlyDictionary<string, string>> changes = _specialistBook is null
            ? new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
            : SpecialistPrismChanges();
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(_current.Path) + "-副本.pzfx",
        };
        picker.FileTypeChoices.Add("GraphPad Prism PZFX", new List<string> { ".pzfx" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        Windows.Storage.StorageFile? target = await picker.PickSaveFileAsync();
        if (target is null) return;
        if (string.Equals(ArchivePath.Canonical(target.Path), ArchivePath.Canonical(_current.Path), ArchivePath.Comparison))
        {
            await ShowMessageAsync("没有保存副本", "副本不能覆盖原文件。");
            return;
        }
        book.Write(target.Path, changes);
        StatusText.Text = $"PZFX 副本已保存到 {target.Path}";
        await ShowMessageAsync("已保存副本", $"已通过 PrismBook.Write 写出 PZFX：{Environment.NewLine}{target.Path}");
    }

    private async Task ShowAssaySummaryAsync(string path, AssaySummary summary)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = path, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        panel.Children.Add(new TextBlock { Text = summary.Heading, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = summary.Note, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock
        {
            Text = "列：" + string.Join(" · ", summary.Columns),
            TextWrapping = TextWrapping.Wrap,
        });
        foreach (IReadOnlyList<string> row in summary.Rows)
            panel.Children.Add(new TextBlock
            {
                Text = string.Join("  |  ", row),
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
            });
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "采集元数据（只读）",
            Content = new ScrollViewer
            {
                MaxHeight = 460,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = panel,
            },
            CloseButtonText = "关闭",
        };
        await dialog.ShowAsync();
    }

    private async Task ShowImageJActionAsync(EntryItem item, int choice)
    {
        switch (choice)
        {
            case 0:
                await LaunchSpecialistImageJAsync(item, areaRoi: false);
                break;
            case 1:
                await LaunchSpecialistImageJAsync(item, areaRoi: true);
                break;
            case 2:
                await DrainSpecialistImageJAsync(item.Path);
                break;
            default:
                await ShowSpecialistRecoveryAsync();
                break;
        }
    }

    private async Task LaunchSpecialistImageJAsync(EntryItem item, bool areaRoi)
    {
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
        };
        picker.FileTypeFilter.Add(".exe");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        Windows.Storage.StorageFile? application = await picker.PickSingleFileAsync();
        if (application is null) return;

        ImageJHandoffPlan plan = ImageJHandoff.Prepare(item.Path, _root, application.Path);
        string token = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8];
        string csv = Path.Combine(plan.Spool.Folder, "measurement-" + token + ".csv");
        string partial = csv + ".part";
        string macro = Path.Combine(plan.Spool.Folder, "measure.ijm");
        File.WriteAllText(macro, BuildSpecialistImageJMacro(plan.Receipt.File, csv, partial, areaRoi), new UTF8Encoding(false));

        var start = new ProcessStartInfo(plan.Request.ApplicationPath!)
        {
            UseShellExecute = false,
            WorkingDirectory = plan.Request.WorkingDirectory,
        };
        start.ArgumentList.Add("-macro");
        start.ArgumentList.Add(macro);
        start.ArgumentList.Add(plan.Request.Arguments);
        using Process process = Process.Start(start) ?? throw new ReadIssueException("ImageJ/Fiji 未能启动；宏和暂存目录仍保留。");
        _specialistImageJSessions[plan.Spool.Folder] = new SpecialistImageJSession(plan, macro);
        ImageJDrainResult drain = await DrainSpecialistSpoolAsync(plan.Spool);
        string result = drain.Files.Count == 0
            ? "启动成功；目前尚无已归档结果。测量完成后，请再次选择“检查并归档测量结果”。"
            : $"启动成功，并已归档 {drain.Files.Count} 个测量结果。";
        await ShowSpecialistDrainMessageAsync(item.Path, plan.Spool.Folder, macro, drain, result);
    }

    private static string BuildSpecialistImageJMacro(string source, string csv, string partial, bool areaRoi)
    {
        if (source.Contains('\n') || source.Contains('\r') || csv.Contains('\n') || csv.Contains('\r'))
            throw new ReadIssueException("路径包含换行符，不能安全写入 ImageJ 宏。");
        return $$"""
// LabArchive measurement macro. Run by ImageJ/Fiji with -macro and the source path argument.
source = getArgument();
originalName = {{MacroString(Path.GetFileName(source))}};
output = {{MacroString(csv)}};
partial = {{MacroString(partial)}};
scope = "{{(areaRoi ? "area-roi" : "whole-plane")}}";
open(source);
imageId = getImageID();
selectImage(imageId);
if (getTitle() != originalName) rename(originalName);
if ({{(areaRoi ? "true" : "false")}}) {
    setTool("rectangle");
    waitForUser("Select an area ROI, then click OK to measure.");
    selectionType = selectionType();
    if (selectionType == -1) exit("LabArchive: no ROI selected; nothing was written.");
    getSelectionBounds(x, y, width, height);
    if (width <= 0 || height <= 0) exit("LabArchive: ROI has no area; nothing was written.");
    makeRectangle(x, y, width, height);
} else {
    run("Select All");
}
run("Set Measurements...", "area mean min max std redirect=None decimal=6");
getRawStatistics(pixels, mean, minimum, maximum, stddev, histogram);
if (nSlices > 1) Stack.getPosition(channel, slice, frame);
else { channel = 1; slice = 1; frame = 1; }
unit = getInfo("image.unit");
if (unit == "" || unit == "null" || unit == "undefined") unit = "pixel";
if (pixels <= 0 || mean != mean || minimum != minimum || maximum != maximum || stddev != stddev)
    exit("LabArchive: invalid measurements; nothing was written.");
function csvField(value) {
    value = "" + value;
    value = replace(value, "\"", "\"\"");
    return "\"" + value + "\"";
}
row = csvField(originalName) + "," + csvField(scope) + "," + d2s(channel, 0) + "," +
      d2s(slice, 0) + "," + d2s(frame, 0) + "," + csvField(unit) + "," +
      d2s(pixels, 6) + "," + d2s(mean, 6) + "," + d2s(minimum, 6) + "," +
      d2s(maximum, 6) + "," + d2s(stddev, 6);
File.open(partial);
print("{{string.Join(",", ImageJReceipt.Header)}}");
print(row);
File.close();
File.rename(partial, output);
if (!File.exists(output)) exit("LabArchive: could not publish the measurement CSV; partial file retained.");
""";
    }

    private static string MacroString(string value)
    {
        var text = new StringBuilder("\"");
        foreach (char ch in value)
        {
            if (ch is '\\' or '"') text.Append('\\');
            text.Append(ch);
        }
        return text.Append('"').ToString();
    }

    private async Task DrainSpecialistImageJAsync(string source)
    {
        var matching = _specialistImageJSessions.Values
            .Where(s => string.Equals(s.Plan.Receipt.File, source, ArchivePath.Comparison))
            .ToArray();
        if (matching.Length == 0)
        {
            await ShowMessageAsync("检查测量结果", "本次应用会话没有这张图片的暂存句柄。请重新发起测量；已有暂存文件不会被删除。");
            return;
        }
        var all = new List<ImageJDrainResult>();
        foreach (SpecialistImageJSession session in matching)
            all.Add(await DrainSpecialistSpoolAsync(session.Plan.Spool));
        ImageJDrainResult drain = new(
            all.SelectMany(r => r.Files).ToArray(),
            all.SelectMany(r => r.Pending).ToArray(),
            all.Any(r => r.More));
        string message = drain.Files.Count == 0
            ? "没有新的完整结果。若 ImageJ 仍在测量，请稍后重试；部分或校验失败的文件会保留。"
            : $"已归档 {drain.Files.Count} 个完整测量结果。";
        await ShowSpecialistDrainMessageAsync(source, matching[0].Plan.Spool.Folder, matching[0].MacroPath, drain, message);
    }

    private Task<ImageJDrainResult> DrainSpecialistSpoolAsync(ImageJResultSpool spool) =>
        Task.FromResult(spool.Drain());

    private Task ShowSpecialistDrainMessageAsync(string source, string spool, string macro,
        ImageJDrainResult drain, string message)
    {
        var text = new StringBuilder(message);
        text.AppendLine().AppendLine().AppendLine("原图：").AppendLine(source);
        text.AppendLine().AppendLine("暂存目录：").AppendLine(spool);
        text.AppendLine().AppendLine("宏：").AppendLine(macro);
        if (drain.Files.Count > 0)
            text.AppendLine().AppendLine("已归档：").AppendLine(string.Join(Environment.NewLine, drain.Files));
        if (drain.Pending.Count > 0)
            text.AppendLine().AppendLine("保留待处理：").AppendLine(string.Join(Environment.NewLine, drain.Pending));
        if (drain.More) text.AppendLine().AppendLine("还有更多结果，请再次检查。");
        return ShowMessageAsync("ImageJ 测量", text.ToString());
    }

    private async Task ShowSpecialistRecoveryAsync()
    {
        string baseFolder = Path.Combine(Path.GetTempPath(), SpecialistSpoolBase);
        ImageJRecoveryInventory inventory = ImageJRecovery.Read(baseFolder);
        var text = new StringBuilder();
        text.AppendLine($"完整 CSV：{inventory.Csv}；部分文件：{inventory.Partial}");
        text.AppendLine("这里只列出临时记录，不自动归档未知会话的结果。");
        if (inventory.Sessions.Count > 0)
            text.AppendLine().AppendLine(string.Join(Environment.NewLine, inventory.Sessions));
        text.AppendLine().AppendLine("暂存目录：").Append(baseFolder);
        await ShowMessageAsync("ImageJ 测量暂存记录", text.ToString());
    }

    private void ResetSpecialistState()
    {
        _specialistBook = null;
        _specialistSource = null;
        _specialistStamp = null;
        _specialistSheetId = null;
        _specialistDrafts.Clear();
        _suppressSheetSelection = true;
        SheetBox.ItemsSource = null;
        SheetBox.SelectedIndex = -1;
        SheetBox.Visibility = Visibility.Collapsed;
        _suppressSheetSelection = false;
        TableList.ItemsSource = null;
        SaveButton.IsEnabled = false;
        SaveCopyButton.IsEnabled = _current is not null;
    }
}
