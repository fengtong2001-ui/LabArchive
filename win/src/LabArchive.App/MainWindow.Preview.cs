using LabArchive.App.Models;
using LabArchive.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI;

namespace LabArchive.App;

public sealed partial class MainWindow
{
    private const int EditRowCap = 1000;
    private const int EditColumnCap = 60;

    private PdfDocument? _pdf;
    private int _pdfPage;
    private int _previewGeneration;
    private Workbook? _workbook;
    private string? _activeSheetId;
    private readonly Dictionary<string, List<RowItem>> _workbookDrafts = new(StringComparer.Ordinal);
    private bool _suppressSheetSelection;

    private enum Panel { None, Text, Table, Image, Info }

    private void ClearPreview()
    {
        _current = null;
        _selectedPath = null;
        ResetEditState();
        ResetSpecialistState();
        ReleasePdf();
        ReleaseWorkbook();
        PreviewTitle.Text = "未选择文件";
        PreviewMeta.Text = "";
        NoticeText.Text = "";
        ShowPanel(Panel.None);
        EditButton.IsEnabled = false;
        SaveButton.IsEnabled = false;
        SaveCopyButton.IsEnabled = false;
        SpecialistButton.IsEnabled = false;
        OpenDefaultButton.IsEnabled = false;
        RevealButton.IsEnabled = false;
        EditButton.Content = "编辑";
    }

    private void ReleasePdf()
    {
        _pdf = null;
        _pdfPage = 0;
        PdfPrevButton.Visibility = Visibility.Collapsed;
        PdfNextButton.Visibility = Visibility.Collapsed;
    }

    private void ReleaseWorkbook()
    {
        _workbook = null;
        _activeSheetId = null;
        _workbookDrafts.Clear();
        _suppressSheetSelection = true;
        SheetBox.ItemsSource = null;
        SheetBox.SelectedIndex = -1;
        SheetBox.Visibility = Visibility.Collapsed;
        _suppressSheetSelection = false;
    }

    private void ResetEditState()
    {
        _editing = false;
        _editStamp = null;
        _editText = null;
        _editTable = null;
        _editRows = null;
        _editWorkbook = null;
        EditButton.Content = "编辑";
        SaveButton.IsEnabled = false;
        TextEditor.IsReadOnly = true;
    }

    private void ShowPanel(Panel panel)
    {
        EmptyHint.Visibility = panel == Panel.None ? Visibility.Visible : Visibility.Collapsed;
        TextEditor.Visibility = panel == Panel.Text ? Visibility.Visible : Visibility.Collapsed;
        TableList.Visibility = panel == Panel.Table ? Visibility.Visible : Visibility.Collapsed;
        ImageScroll.Visibility = panel == Panel.Image ? Visibility.Visible : Visibility.Collapsed;
        InfoPanel.Visibility = panel == Panel.Info ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowPreview(EntryItem item)
    {
        _current = item;
        _selectedPath = item.Path;
        _previewGeneration++;
        ResetEditState();
        ResetSpecialistState();
        ReleasePdf();
        ReleaseWorkbook();

        PreviewTitle.Text = item.Title;
        PreviewMeta.Text = $"{item.KindName} · {item.SizeText} · 修改于 {item.ModifiedText}";
        OpenDefaultButton.IsEnabled = true;
        RevealButton.IsEnabled = true;
        SaveCopyButton.IsEnabled = true;
        SpecialistButton.IsEnabled = item.Entry.Extension is "pzfx" or "pzf" or "fcs" or "wsp" ||
            FileTypes.Image.Contains(item.Entry.Extension);
        EditButton.IsEnabled = false;
        NoticeText.Text = "";

        string extension = item.Entry.Extension;
        if (extension is "csv" or "tsv") ShowTablePreview(item);
        else if (extension == "xlsx") ShowWorkbookPreview(item);
        else if (extension is "docx" or "pptx") ShowOfficePreview(item);
        else if (extension == "pdf") _ = ShowPdfPreviewAsync(item, _previewGeneration);
        else if (FileTypes.Text.Contains(extension)) ShowTextPreview(item);
        else if (FileTypes.Image.Contains(extension)) ShowImagePreview(item);
        else ShowInfo(item, "这个格式没有内嵌预览，可以用默认应用打开。");
    }

    private async Task ShowPdfPreviewAsync(EntryItem item, int generation)
    {
        ShowPanel(Panel.Image);
        NoticeText.Text = "正在渲染 PDF…";
        try
        {
            StorageFile file = await StorageFile.GetFileFromPathAsync(item.Path);
            PdfDocument document = await PdfDocument.LoadFromFileAsync(file);
            if (generation != _previewGeneration) return;
            _pdf = document;
            _pdfPage = 0;
            await RenderPdfPageAsync(generation);
        }
        catch (Exception)
        {
            if (generation != _previewGeneration) return;
            ShowInfo(item, "无法在应用内显示这个 PDF，可以用默认应用打开。");
        }
    }

    private async Task RenderPdfPageAsync(int generation)
    {
        if (_pdf is null || _current is null) return;
        using PdfPage page = _pdf.GetPage((uint)_pdfPage);
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream);
        if (generation != _previewGeneration) return;

        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        if (generation != _previewGeneration) return;

        PreviewImage.Source = bitmap;
        int count = (int)_pdf.PageCount;
        PdfPrevButton.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        PdfNextButton.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        PdfPrevButton.IsEnabled = _pdfPage > 0;
        PdfNextButton.IsEnabled = _pdfPage + 1 < count;
        NoticeText.Text = count > 1 ? $"第 {_pdfPage + 1} / {count} 页" : "";
    }

    private async void OnPdfPrevClick(object sender, RoutedEventArgs e)
    {
        if (_pdf is null || _pdfPage <= 0) return;
        _pdfPage--;
        await RenderPdfPageAsync(_previewGeneration);
    }

    private async void OnPdfNextClick(object sender, RoutedEventArgs e)
    {
        if (_pdf is null || _pdfPage + 1 >= _pdf.PageCount) return;
        _pdfPage++;
        await RenderPdfPageAsync(_previewGeneration);
    }

    private void ShowOfficePreview(EntryItem item)
    {
        try
        {
            OfficeDocument document = OfficeDocument.Load(item.Path);
            TextEditor.Text = document.Kind == OfficeDocumentKind.Document
                ? string.Join(Environment.NewLine + Environment.NewLine, document.Paragraphs)
                : string.Join(Environment.NewLine + Environment.NewLine,
                    document.Slides.Select(slide => slide.Label + Environment.NewLine +
                        string.Join(Environment.NewLine, slide.Paragraphs)));
            TextEditor.IsReadOnly = true;
            TextEditor.TextWrapping = document.Kind == OfficeDocumentKind.Document
                ? TextWrapping.Wrap : TextWrapping.NoWrap;
            ShowPanel(Panel.Text);
            NoticeText.Text = "这里显示文档正文的文字预览；图片、排版和批注请用默认应用查看。";
        }
        catch (Exception error) when (error is ReadIssueException or IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidDataException)
        {
            ShowInfo(item, $"无法在应用内预览这个文档：{error.Message}");
        }
    }

    private void ShowWorkbookPreview(EntryItem item)
    {
        try
        {
            _workbook = Workbook.Load(item.Path);
            EditButton.IsEnabled = true;
            OpenWorkbookSheet(0, editing: false);
            NoticeText.Text = WorkbookNotice(_workbook.Sheets[0]);
        }
        catch (Exception error) when (error is ReadIssueException or IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidDataException)
        {
            ShowInfo(item, $"无法在应用内显示这个工作簿：{error.Message}");
        }
    }

    private static string WorkbookNotice(WorkbookSheet sheet) =>
        sheet.RowCount > EditRowCap || sheet.ColumnCount > EditColumnCap
            ? $"表格较大，只显示前 {EditRowCap} 行、{EditColumnCap} 列。"
            : "";

    private void OpenWorkbookSheet(int index, bool editing)
    {
        if (_workbook is null || index < 0 || index >= _workbook.Sheets.Count) return;
        WorkbookSheet sheet = _workbook.Sheets[index];
        _activeSheetId = sheet.Id;
        if (!_workbookDrafts.TryGetValue(sheet.Id, out List<RowItem>? rows))
        {
            rows = WorkbookRows(_workbook, sheet, editing);
            if (editing) _workbookDrafts[sheet.Id] = rows;
        }
        foreach (RowItem row in rows)
            foreach (CellItem cell in row.Cells)
                cell.ReadOnly = !editing || cell.IsHeader || cell.Locked;
        TableList.ItemsSource = rows;
        ShowPanel(Panel.Table);
        _suppressSheetSelection = true;
        SheetBox.ItemsSource = _workbook.Sheets.Select(s => s.Name).ToArray();
        SheetBox.SelectedIndex = index;
        SheetBox.Visibility = _workbook.Sheets.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _suppressSheetSelection = false;
        if (editing) NoticeText.Text = WorkbookNotice(sheet);
    }

    private void OnSheetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSheetSelection || _workbook is null || SheetBox.SelectedIndex < 0) return;
        OpenWorkbookSheet(SheetBox.SelectedIndex, _editing);
    }

    private static List<RowItem> WorkbookRows(Workbook workbook, WorkbookSheet sheet, bool editing)
    {
        int columns = Math.Min(sheet.ColumnCount, EditColumnCap);
        int count = Math.Min(sheet.RowCount, EditRowCap);
        var output = new List<RowItem>(count + 1) { HeaderRow(columns) };
        for (int r = 0; r < count; r++)
        {
            var cells = new List<CellItem>(columns);
            for (int c = 0; c < columns; c++)
            {
                string address = GridAddress.Column(c) + (r + 1);
                string value = sheet.Cells.TryGetValue(address, out string? text) ? text : "";
                SheetLook look = workbook.LookOf(sheet.Id, address);
                cells.Add(new CellItem(address, value)
                {
                    Locked = !Workbook.IsEditable(sheet, address),
                    Bold = look.Bold,
                    Background = Brush(look.Background),
                });
                if (!editing && value.Length != 0) cells[^1].Value = look.Render(value);
            }
            output.Add(new RowItem(r, cells));
        }
        return output;
    }

    private static Brush? Brush(string? argb)
    {
        if (argb is not { Length: 8 }) return null;
        try
        {
            byte a = byte.Parse(argb.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
            byte r = byte.Parse(argb.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
            byte g = byte.Parse(argb.AsSpan(4, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
            byte b = byte.Parse(argb.AsSpan(6, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
            return a == 0 ? null : new SolidColorBrush(Color.FromArgb(a, r, g, b));
        }
        catch (FormatException) { return null; }
        catch (OverflowException) { return null; }
    }

    private void ShowTextPreview(EntryItem item)
    {
        TextPreview? preview = TextPreviewReader.Read(item.Path);
        if (preview is null)
        {
            ShowInfo(item, "无法读取这个文件。");
            return;
        }
        TextEditor.Text = preview.Text;
        TextEditor.TextWrapping = TextWrapping.NoWrap;
        TextEditor.IsReadOnly = true;
        ShowPanel(Panel.Text);
        EditButton.IsEnabled = true;
        NoticeText.Text = preview.Truncated ? "文件较大，这里只显示开头部分。" : "";
    }

    private void ShowTablePreview(EntryItem item)
    {
        TextPreview? preview = TextPreviewReader.Read(item.Path);
        if (preview is null)
        {
            ShowInfo(item, "无法读取这个文件。");
            return;
        }
        char separator = DelimitedTable.DelimiterFor(item.Entry.Extension, preview.Text);
        List<List<string>> rows = DelimitedPreview.Parse(preview.Text, separator, preview.Truncated);
        TableList.ItemsSource = ReadOnlyRows(rows, DelimitedPreview.ColumnLimit);
        ShowPanel(Panel.Table);
        EditButton.IsEnabled = true;
        NoticeText.Text = rows.Count > DelimitedPreview.RowLimit || preview.Truncated
            ? $"表格较大，预览只显示前 {DelimitedPreview.RowLimit} 行、{DelimitedPreview.ColumnLimit} 列。"
            : "";
    }

    private void ShowImagePreview(EntryItem item)
    {
        try
        {
            PreviewImage.Source = new BitmapImage(new Uri(item.Path));
            ShowPanel(Panel.Image);
            EditButton.IsEnabled = false;
        }
        catch (Exception)
        {
            ShowInfo(item, "这个图片格式无法在应用内显示，可以用默认应用打开。");
        }
    }

    private void OnImageFailed(object sender, ExceptionRoutedEventArgs e)
    {
        if (_current is null) return;
        EntryItem item = _current;
        ShowInfo(item, "这个图片格式无法在应用内显示，可以用默认应用打开。");
    }

    private void ShowInfo(EntryItem item, string reason)
    {
        InfoText.Text = $"{reason}{Environment.NewLine}{Environment.NewLine}{item.Path}";
        ShowPanel(Panel.Info);
        EditButton.IsEnabled = false;
        NoticeText.Text = "";
    }

    private static RowItem HeaderRow(int columns)
    {
        var cells = new List<CellItem>(columns);
        for (int c = 0; c < columns; c++)
            cells.Add(new CellItem("", GridAddress.Column(c), header: true));
        return new RowItem(-1, cells, header: true);
    }

    private static List<RowItem> ReadOnlyRows(List<List<string>> rows, int columnCap)
    {
        int columns = 0;
        foreach (List<string> row in rows) columns = Math.Max(columns, Math.Min(row.Count, columnCap));

        var output = new List<RowItem>(rows.Count + 1) { HeaderRow(columns) };
        for (int r = 0; r < rows.Count; r++)
        {
            var cells = new List<CellItem>(columns);
            for (int c = 0; c < columns; c++)
                cells.Add(new CellItem(GridAddress.Column(c) + (r + 1), c < rows[r].Count ? rows[r][c] : ""));
            output.Add(new RowItem(r, cells));
        }
        return output;
    }

    private static List<RowItem> EditableRows(DelimitedTable table)
    {
        int columns = 0;
        foreach (IReadOnlyList<string> row in table.Rows)
            columns = Math.Max(columns, Math.Min(row.Count, EditColumnCap));

        var output = new List<RowItem> { HeaderRow(columns) };
        int rows = Math.Min(table.Rows.Count, EditRowCap);
        for (int r = 0; r < rows; r++)
        {
            var cells = new List<CellItem>(columns);
            for (int c = 0; c < columns; c++)
                cells.Add(new CellItem(
                    GridAddress.Column(c) + (r + 1),
                    c < table.Rows[r].Count ? table.Rows[r][c] : ""));
            output.Add(new RowItem(r, cells));
        }
        return output;
    }
}
