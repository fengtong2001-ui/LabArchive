#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Xml;
using LabArchive.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace LabArchive.DeskSpike;

/// <summary>
/// Renders the real contents of one file on the paper. Every reader is read-only: text and
/// delimited tables go through Core's encoding-aware readers, workbooks and Office packages through
/// Core's parsers, and PDFs through the platform renderer. A file that cannot be read leaves its
/// reason on the paper instead of taking the window down.
/// </summary>
public sealed partial class SheetHost : UserControl
{
    private const int RowCap = 200;
    private const int ColumnCap = 40;

    private PdfDocument? _pdf;
    private Image? _pdfImage;
    private TextBlock? _pdfLabel;
    private Button? _pdfPrevious;
    private Button? _pdfNext;
    private int _pdfPage;
    private int _generation;

    public SheetHost() => InitializeComponent();

    internal async Task LoadAsync(string path)
    {
        _generation++;
        ReleasePdf();
        Bar.Children.Clear();
        Body.Child = null;
        SetNotice("");
        AutomationProperties.SetName(this, $"文件内容 {Path.GetFileName(path)}");

        string extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        try
        {
            if (extension is "txt" or "md") ShowText(path);
            else if (extension is "csv" or "tsv") ShowDelimited(path);
            else if (extension == "xlsx") ShowWorkbook(path);
            else if (extension == "pdf") await ShowPdfAsync(path, _generation);
            else if (extension is "docx" or "pptx") ShowOffice(path);
            else if (FileTypes.Image.Contains(extension)) ShowImage(path);
            else ShowError("这个格式没有内嵌预览。");
        }
        catch (Exception error) when (error is ReadIssueException or IOException or UnauthorizedAccessException
            or InvalidDataException or XmlException or ArgumentException or NotSupportedException or COMException)
        {
            ShowError(error.Message);
        }
    }

    private void ShowText(string path)
    {
        TextPreview? preview = TextPreviewReader.Read(path);
        if (preview is null)
        {
            ShowError("无法读取这个文件。");
            return;
        }

        var box = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            FontSize = 16,
            TextWrapping = TextWrapping.NoWrap,
            BorderThickness = new Thickness(0),
            Background = DemoView.Brush(0xFFFFFF, 0),
            Padding = new Thickness(4),
            MinWidth = 700,
            VerticalAlignment = VerticalAlignment.Top
        };
        box.Text = preview.Text;
        AutomationProperties.SetName(box, "文本内容");
        Body.Child = Scroll(box);
        SetNotice(preview.Truncated ? "文件较大，这里只显示开头部分。" : "");
    }

    private void ShowDelimited(string path)
    {
        DelimitedTable table = DelimitedTable.Load(path);
        if (table.Rows.Count == 0)
        {
            ShowError("这个表格没有内容。");
            return;
        }

        int columns = Math.Min(table.Rows.Max(row => row.Count), ColumnCap);
        var headers = new string[columns];
        for (int column = 0; column < columns; column++)
            headers[column] = column < table.Rows[0].Count ? table.Rows[0][column] : "";

        var body = new List<IReadOnlyList<GridCell>>(Math.Min(table.Rows.Count - 1, RowCap));
        for (int row = 1; row < table.Rows.Count && body.Count < RowCap; row++)
        {
            var line = new List<GridCell>(columns);
            for (int column = 0; column < columns; column++)
                line.Add(new GridCell(column < table.Rows[row].Count ? table.Rows[row][column] : ""));
            body.Add(line);
        }

        Body.Child = BuildGrid(headers, body, firstRowNumber: 2);
        bool clipped = table.Rows.Count - 1 > RowCap || table.Rows.Max(row => row.Count) > ColumnCap;
        SetNotice(clipped ? $"表格较大，只显示前 {RowCap} 行、{ColumnCap} 列。" : "");
    }

    private void ShowWorkbook(string path)
    {
        Workbook workbook = Workbook.Load(path);
        ShowSheet(workbook, 0);
    }

    private void ShowSheet(Workbook workbook, int selected)
    {
        Bar.Children.Clear();
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        for (int index = 0; index < workbook.Sheets.Count; index++)
        {
            int current = index;
            Button tab = DemoView.ActionButton(workbook.Sheets[index].Name, primary: index == selected);
            AutomationProperties.SetName(tab, $"工作表 {workbook.Sheets[index].Name}");
            tab.Click += (_, _) => ShowSheet(workbook, current);
            tabs.Children.Add(tab);
        }

        Bar.Children.Add(tabs);

        WorkbookSheet sheet = workbook.Sheets[selected];
        int columns = Math.Min(sheet.ColumnCount, ColumnCap);
        int rows = Math.Min(sheet.RowCount, RowCap);
        var headers = new string[columns];
        for (int column = 0; column < columns; column++)
            headers[column] = GridAddress.Column(column);

        var body = new List<IReadOnlyList<GridCell>>(rows);
        for (int row = 0; row < rows; row++)
        {
            var line = new List<GridCell>(columns);
            for (int column = 0; column < columns; column++)
            {
                string address = GridAddress.Column(column) + (row + 1);
                string value = sheet.Cells.TryGetValue(address, out string? text) ? text : "";
                SheetLook look = workbook.LookOf(sheet.Id, address);
                if (value.Length != 0) value = look.Render(value);
                line.Add(new GridCell(value, look.Bold, BrushFromArgb(look.Background)));
            }
            body.Add(line);
        }

        Body.Child = BuildGrid(headers, body, firstRowNumber: 1);
        bool clipped = sheet.RowCount > RowCap || sheet.ColumnCount > ColumnCap;
        SetNotice(clipped ? $"表格较大，只显示前 {RowCap} 行、{ColumnCap} 列。" : "");
    }

    private async Task ShowPdfAsync(string path, int generation)
    {
        StorageFile file = await StorageFile.GetFileFromPathAsync(path);
        PdfDocument document = await PdfDocument.LoadFromFileAsync(file);
        if (generation != _generation) return;

        _pdf = document;
        _pdfPage = 0;
        _pdfImage = new Image { Stretch = Stretch.Uniform, MaxWidth = 700 };
        _pdfLabel = DemoView.Label("", 15, 0x485D67);
        _pdfPrevious = DemoView.ActionButton("上一页");
        _pdfNext = DemoView.ActionButton("下一页");
        AutomationProperties.SetName(_pdfPrevious, "上一页");
        AutomationProperties.SetName(_pdfNext, "下一页");
        _pdfPrevious.Click += async (_, _) => await StepPdfAsync(-1, generation);
        _pdfNext.Click += async (_, _) => await StepPdfAsync(1, generation);
        Bar.Children.Add(_pdfPrevious);
        Bar.Children.Add(_pdfNext);
        Bar.Children.Add(_pdfLabel);
        Body.Child = Scroll(_pdfImage);
        SetNotice("只渲染当前页；要连续阅读请用默认应用打开。");
        await RenderPdfAsync(generation);
    }

    private async Task StepPdfAsync(int delta, int generation)
    {
        if (_pdf is null || _pdfPage + delta < 0 || _pdfPage + delta >= _pdf.PageCount) return;
        _pdfPage += delta;
        await RenderPdfAsync(generation);
    }

    private async Task RenderPdfAsync(int generation)
    {
        if (_pdf is null || _pdfImage is null) return;
        using PdfPage page = _pdf.GetPage((uint)_pdfPage);
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream);
        if (generation != _generation) return;

        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        if (generation != _generation) return;

        _pdfImage.Source = bitmap;
        int count = (int)_pdf.PageCount;
        if (_pdfPrevious is not null) _pdfPrevious.IsEnabled = _pdfPage > 0;
        if (_pdfNext is not null) _pdfNext.IsEnabled = _pdfPage + 1 < count;
        if (_pdfLabel is not null) _pdfLabel.Text = $"第 {_pdfPage + 1} / {count} 页";
    }

    private void ShowOffice(string path)
    {
        OfficeDocument document = OfficeDocument.Load(path);
        var page = new StackPanel { Spacing = 10, Padding = new Thickness(10, 6, 10, 6) };
        if (!string.IsNullOrWhiteSpace(document.Title))
            page.Children.Add(DemoView.Label(document.Title, 22, 0x233843, FontWeights.SemiBold));

        if (document.Kind == OfficeDocumentKind.Document)
        {
            foreach (string paragraph in document.Paragraphs)
                page.Children.Add(Paragraph(paragraph));
            SetNotice("这里显示文档正文的文字；图片、排版和批注请用默认应用查看。");
        }
        else
        {
            foreach (OfficeSlide slide in document.Slides)
            {
                page.Children.Add(DemoView.Label(slide.Label, 16, 0x335968, FontWeights.SemiBold));
                foreach (string paragraph in slide.Paragraphs)
                    page.Children.Add(Paragraph(paragraph));
            }
            SetNotice("按幻灯片分组显示文字；图片、版式和动画请用默认应用查看。");
        }

        Body.Child = Scroll(page);
    }

    private void ShowImage(string path)
    {
        var image = new Image
        {
            Source = new BitmapImage(new Uri(path)),
            Stretch = Stretch.Uniform,
            MaxWidth = 700
        };
        image.ImageFailed += (_, _) => ShowError("这个图片格式无法在应用内显示。");
        Body.Child = Scroll(image);
    }

    private void ShowError(string message)
    {
        ReleasePdf();
        Bar.Children.Clear();
        Body.Child = new TextBlock
        {
            Text = message,
            FontSize = 16,
            Foreground = DemoView.Brush(0x8A3A2B),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(16)
        };
        SetNotice("");
    }

    private void SetNotice(string text)
    {
        Notice.Text = text;
        Notice.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ReleasePdf()
    {
        _pdf = null;
        _pdfImage = null;
        _pdfLabel = null;
        _pdfPrevious = null;
        _pdfNext = null;
        _pdfPage = 0;
    }

    private static TextBlock Paragraph(string text) => new()
    {
        Text = text,
        FontSize = 16,
        Foreground = DemoView.Brush(0x213845),
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 26
    };

    private static ScrollViewer Scroll(FrameworkElement content) => new()
    {
        Content = content,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalContentAlignment = HorizontalAlignment.Left,
        VerticalContentAlignment = VerticalAlignment.Top
    };

    private static ScrollViewer BuildGrid(
        IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<GridCell>> rows, int firstRowNumber)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        for (int column = 0; column < headers.Count; column++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColumnWidth(headers, rows, column)) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int row = 0; row < rows.Count; row++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Add(grid, Cell("", header: true), 0, 0);
        for (int column = 0; column < headers.Count; column++)
            Add(grid, Cell(headers[column], header: true), 0, column + 1);

        for (int row = 0; row < rows.Count; row++)
        {
            Add(grid, Cell((row + firstRowNumber).ToString(CultureInfo.InvariantCulture), header: true), row + 1, 0);
            for (int column = 0; column < headers.Count; column++)
            {
                GridCell value = column < rows[row].Count ? rows[row][column] : new GridCell("");
                Add(grid, Cell(value.Text, header: false, value.Bold, value.Background), row + 1, column + 1);
            }
        }

        return Scroll(grid);
    }

    private static void Add(Grid grid, FrameworkElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static double ColumnWidth(
        IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<GridCell>> rows, int column)
    {
        int longest = headers[column].Length;
        foreach (IReadOnlyList<GridCell> row in rows)
            if (column < row.Count) longest = Math.Max(longest, row[column].Text.Length);
        return Math.Clamp(longest * 10 + 26, 76, 320);
    }

    private static Border Cell(string text, bool header, bool bold = false, SolidColorBrush? background = null)
    {
        var cell = new Border
        {
            BorderBrush = DemoView.Brush(0xD9E1E3),
            BorderThickness = new Thickness(0, 0, 1, 1),
            Background = background ?? DemoView.Brush(header ? 0xF1F4F3u : 0xFFFFFFu),
            Padding = new Thickness(10, 7, 10, 7),
            MinHeight = 34
        };
        cell.Child = new TextBlock
        {
            Text = text,
            FontSize = 15,
            Foreground = DemoView.Brush(header ? 0x354C58u : 0x213845u),
            FontWeight = bold || header ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center
        };
        return cell;
    }

    /// <summary>Workbook fills store "AARRGGBB"; anything else leaves the cell on the paper's own white.</summary>
    private static SolidColorBrush? BrushFromArgb(string? argb)
    {
        if (argb is not { Length: 8 }) return null;
        if (!byte.TryParse(argb.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a) ||
            !byte.TryParse(argb.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) ||
            !byte.TryParse(argb.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) ||
            !byte.TryParse(argb.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return null;
        }
        return a == 0 ? null : DemoView.Brush((uint)((r << 16) | (g << 8) | b), a);
    }

    private sealed record GridCell(string Text, bool Bold = false, SolidColorBrush? Background = null);
}
