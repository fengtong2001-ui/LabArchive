using System.Diagnostics;
using LabArchive.App.Models;
using LabArchive.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LabArchive.App;

public sealed partial class MainWindow
{
    private Workbook? _editWorkbook;

    private async void OnEditClick(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        if (_editing)
        {
            ResetEditState();
            ShowPreview(_current);
            return;
        }
        try
        {
            BeginEdit(_current);
        }
        catch (Exception error) when (error is ReadIssueException or IOException or UnauthorizedAccessException)
        {
            await ShowMessageAsync("无法进入编辑", error.Message);
        }
    }

    private void BeginEdit(EntryItem item)
    {
        if (item.Entry.Extension == "xlsx")
        {
            (SourceStamp stamp, Workbook workbook) = OriginalSave.OpenSnapshot(item.Path, Workbook.Load);
            _editStamp = stamp;
            _editWorkbook = workbook;
            _workbook = workbook;
            _workbookDrafts.Clear();
            OpenWorkbookSheet(0, editing: true);
        }
        else if (item.Entry.Extension is "csv" or "tsv")
        {
            (SourceStamp stamp, DelimitedTable table) = OriginalSave.OpenSnapshot(item.Path, DelimitedTable.Load);
            _editStamp = stamp;
            _editTable = table;
            _editRows = EditableRows(table);
            foreach (RowItem row in _editRows)
                foreach (CellItem cell in row.Cells)
                    cell.ReadOnly = cell.IsHeader;
            TableList.ItemsSource = _editRows;
            ShowPanel(Panel.Table);
            NoticeText.Text = table.Rows.Count > EditRowCap
                ? $"表格较大，只显示前 {EditRowCap} 行，可编辑范围以此为准。"
                : "";
        }
        else
        {
            (SourceStamp stamp, TextFile text) = OriginalSave.OpenSnapshot(item.Path, TextFile.Load);
            _editStamp = stamp;
            _editText = text;
            TextEditor.Text = text.Value;
            TextEditor.IsReadOnly = false;
            ShowPanel(Panel.Text);
            NoticeText.Text = "";
        }

        _editing = true;
        EditButton.Content = "放弃编辑";
        SaveButton.IsEnabled = true;
    }

    /// <summary>Current content as it would be written, or null when nothing was edited.</summary>
    private byte[]? EditedBytes()
    {
        if (_editWorkbook is not null)
        {
            var sheets = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
            foreach ((string sheetId, List<RowItem> rows) in _workbookDrafts)
            {
                var changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (RowItem row in rows)
                {
                    if (row.IsHeader) continue;
                    foreach (CellItem cell in row.Cells)
                        if (cell.Changed) changes[cell.Address] = cell.Value;
                }
                if (changes.Count > 0) sheets[sheetId] = changes;
            }
            return sheets.Count == 0 ? null : _editWorkbook.Encoded(sheets);
        }
        if (_editTable is not null)
        {
            var changes = new Dictionary<string, string>(StringComparer.Ordinal);
            if (_editRows is not null)
                foreach (RowItem row in _editRows)
                {
                    if (row.IsHeader) continue;
                    foreach (CellItem cell in row.Cells)
                        if (cell.Changed) changes[cell.Address] = cell.Value;
                }
            return changes.Count == 0 ? null : _editTable.Encoded(changes);
        }
        if (_editText is not null)
            return string.Equals(TextEditor.Text, _editText.Value, StringComparison.Ordinal)
                ? null
                : _editText.Encoded(TextEditor.Text);
        return null;
    }

    private void OnCellTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_editing && sender is TextBox { DataContext: CellItem cell, IsReadOnly: false } editor)
            cell.Value = editor.Text;
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!_editing || _current is null || _editStamp is null) return;
        string source = _current.Path;
        try
        {
            byte[]? payload = EditedBytes();
            if (payload is null)
            {
                NoticeText.Text = "没有改动，原文件未变。";
                return;
            }

            string backup = _editWorkbook is not null
                ? OriginalSave.Replace(source, _root, _editStamp.Value,
                    write: path => File.WriteAllBytes(path, payload),
                    verify: Workbook.Load).Backup
                : _editTable is not null
                    ? OriginalSave.Replace(source, _root, _editStamp.Value,
                        write: path => File.WriteAllBytes(path, payload),
                        verify: DelimitedTable.Load).Backup
                    : OriginalSave.Replace(source, _root, _editStamp.Value,
                        write: path => File.WriteAllBytes(path, payload),
                        verify: TextFile.Load).Backup;

            string message = $"已写回原文件。改动前的内容备份在：{Environment.NewLine}{backup}";
            ResetEditState();
            await LoadAsync(_root, _folder, source);
            NoticeText.Text = message;
            await ShowMessageAsync("已保存", message);
        }
        catch (Exception error) when (error is ReadIssueException or IOException or UnauthorizedAccessException)
        {
            await ShowMessageAsync("没有保存", error.Message);
        }
    }

    private async void OnSaveCopyClick(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        string source = _current.Path;
        string extension = Path.GetExtension(source);
        var picker = new FileSavePicker();
        picker.FileTypeChoices.Add("原始类型", new List<string> { extension.Length == 0 ? ".txt" : extension });
        picker.SuggestedFileName = Path.GetFileNameWithoutExtension(source) + "-副本" + extension;
        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        StorageFile? target = await picker.PickSaveFileAsync();
        if (target is null) return;

        try
        {
            if (string.Equals(ArchivePath.Canonical(target.Path), ArchivePath.Canonical(source), ArchivePath.Comparison))
            {
                await ShowMessageAsync("没有保存副本", "副本不能覆盖正在查看的原文件。");
                return;
            }
            byte[]? payload = _editing ? EditedBytes() : null;
            if (payload is not null) File.WriteAllBytes(target.Path, payload);
            else File.Copy(source, target.Path, overwrite: true);
            StatusText.Text = $"副本已保存到 {target.Path}";
        }
        catch (Exception error) when (error is ReadIssueException or IOException or UnauthorizedAccessException)
        {
            await ShowMessageAsync("没有保存副本", error.Message);
        }
    }

    private void OnOpenDefaultClick(object sender, RoutedEventArgs e) =>
        Launch(() => Process.Start(new ProcessStartInfo(_current!.Path) { UseShellExecute = true }));

    private void OnRevealClick(object sender, RoutedEventArgs e) =>
        Launch(() => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_current!.Path}\"")
        {
            UseShellExecute = true,
        }));

    private void Launch(Func<Process?> start)
    {
        if (_current is null) return;
        try
        {
            start();
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException)
        {
            StatusText.Text = "无法启动系统应用。";
        }
    }
}
