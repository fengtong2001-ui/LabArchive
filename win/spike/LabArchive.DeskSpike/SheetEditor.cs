#nullable enable
using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace LabArchive.DeskSpike;

/// <summary>
/// A sheet of paper that unfolds out of the hotspot it was opened from: it starts small and
/// slightly rotated at the hotspot, then settles flat. Closing folds it back the same way.
/// </summary>
internal sealed class SheetEditor : Grid, IDeskPanel
{
    private const double CurlSize = 30;

    /// First entry keeps the original fake table; the rest are the real files under Assets/Samples.
    private static readonly string[] SampleNames =
    [
        "示例数据", "sample.txt", "sample.csv", "multi.xlsx", "multipage.pdf", "sample.docx", "sample.pptx"
    ];

    private readonly DemoPaper _paper;
    private readonly ContentControl _content = new();

    internal event Action? SaveRequested;
    internal event Action? CancelRequested;
    internal Button CancelButton { get; }

    internal SheetEditor(DemoPaper paper)
    {
        _paper = paper;
        Width = 818;
        RequestedTheme = ElementTheme.Light;
        AutomationProperties.SetName(this, "纸张编辑");

        foreach (var (spread, drop, alpha) in new[] { (4d, 3d, (byte)26), (10d, 9d, (byte)18), (19d, 18d, (byte)12), (30d, 30d, (byte)8) })
            Children.Add(PaperShadow(spread, drop, alpha));

        var face = new Border
        {
            Background = DemoView.Brush(0xFFFDF7),
            BorderBrush = DemoView.Brush(0xDDD4C6),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(43, 32, 43, 30)
        };
        Children.Add(face);
        Children.Add(Curl());

        var title = new TextBox
        {
            Text = paper.Title,
            FontSize = 27,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(12, 6, 12, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = DemoView.Brush(0xFFFFFF),
            BorderBrush = DemoView.Brush(0xD1DADE),
            CornerRadius = new CornerRadius(7),
            Margin = new Thickness(0, 0, 0, 12)
        };
        AutomationProperties.SetName(title, "纸张标题");
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right };
        CancelButton = DemoView.ActionButton("取消");
        CancelButton.Click += (_, _) => CancelRequested?.Invoke();
        var save = DemoView.ActionButton("保存", primary: true);
        save.Click += (_, _) => SaveRequested?.Invoke();
        footer.Children.Add(CancelButton);
        footer.Children.Add(save);

        var sheet = new StackPanel { Spacing = 12 };
        sheet.Children.Add(DemoView.Label("纸张编辑", 16, 0x335968, FontWeights.SemiBold));
        sheet.Children.Add(BuildSamplePicker());
        sheet.Children.Add(title);
        sheet.Children.Add(DemoView.Label($"{paper.Category}  /  {paper.Id}", 16, 0x485D67));
        sheet.Children.Add(_content);
        sheet.Children.Add(footer);
        _content.Content = BuildTable(paper);
        face.Child = sheet;
    }

    /// The picker swaps the paper's content between the demo table and a real sample file,
    /// without leaving the sheet or disturbing the unfold animation.
    private FrameworkElement BuildSamplePicker()
    {
        var picker = new ComboBox
        {
            FontSize = 16,
            MinHeight = 42,
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 300
        };
        AutomationProperties.SetName(picker, "真实样例");
        foreach (string name in SampleNames) picker.Items.Add(name);
        picker.SelectedIndex = 0;
        picker.SelectionChanged += async (_, _) =>
        {
            _content.Content = null;
            if (picker.SelectedIndex == 0)
            {
                _content.Content = BuildTable(_paper);
                return;
            }
            var host = new SheetHost { Height = 430 };
            _content.Content = host;
            await host.LoadAsync(SamplePath(SampleNames[picker.SelectedIndex]));
        };
        return picker;
    }

    private static string SamplePath(string name) =>
        System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Samples", name);

    public void Open(Point origin)
    {
        var visual = ElementCompositionPreview.GetElementVisual(this);
        visual.CenterPoint = new Vector3((float)origin.X, (float)origin.Y, 0);
        visual.Opacity = 0;
        visual.Scale = new Vector3(.6f, .6f, 1);
        visual.RotationAngleInDegrees = -2;
        var easing = DeskMotion.EaseOut(visual.Compositor);
        DeskMotion.Scalar(visual, "Opacity", 0, 1, DeskMotion.PaperMilliseconds, easing);
        DeskMotion.Vector(visual, "Scale", new Vector3(.6f, .6f, 1), Vector3.One, DeskMotion.PaperMilliseconds, easing);
        DeskMotion.Scalar(visual, "RotationAngleInDegrees", -2, 0, DeskMotion.PaperMilliseconds, easing);
    }

    public void Close(Action completed)
    {
        var visual = ElementCompositionPreview.GetElementVisual(this);
        var easing = DeskMotion.EaseIn(visual.Compositor);
        DeskMotion.Batch(visual.Compositor, () =>
        {
            DeskMotion.Scalar(visual, "Opacity", visual.Opacity, 0, DeskMotion.PaperMilliseconds, easing);
            DeskMotion.Vector(visual, "Scale", visual.Scale, new Vector3(.6f, .6f, 1), DeskMotion.PaperMilliseconds, easing);
            DeskMotion.Scalar(visual, "RotationAngleInDegrees", visual.RotationAngleInDegrees, -2, DeskMotion.PaperMilliseconds, easing);
        }, completed);
    }

    /// The paper sits on the desk, so it casts a soft edge shadow that grows with the stack.
    private static Border PaperShadow(double spread, double drop, byte alpha) => new()
    {
        Background = DemoView.Brush(0x1B1408, alpha),
        CornerRadius = new CornerRadius(3 + spread * .6),
        Margin = new Thickness(-spread, drop - spread * .5, -spread, -drop - spread * .5),
        IsHitTestVisible = false
    };

    /// A lifted bottom-right corner: the paper's own shade under the fold plus the fold itself.
    private static Grid Curl()
    {
        var curl = new Grid
        {
            Width = CurlSize,
            Height = CurlSize,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 1, 1),
            IsHitTestVisible = false
        };

        curl.Children.Add(new Path
        {
            Data = DeskMotion.Polygon(new Point(0, CurlSize), new Point(CurlSize, 0), new Point(CurlSize * .55, CurlSize * .55)),
            Fill = new LinearGradientBrush
            {
                StartPoint = new Point(1, 1),
                EndPoint = new Point(.2, .2),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(0, 40, 30, 18), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(52, 40, 30, 18), Offset = 1 }
                }
            }
        });
        curl.Children.Add(new Path
        {
            Data = DeskMotion.Polygon(new Point(0, CurlSize), new Point(CurlSize, 0), new Point(CurlSize, CurlSize)),
            Fill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 1),
                EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(255, 232, 225, 211), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(255, 250, 246, 238), Offset = .62 },
                    new GradientStop { Color = Color.FromArgb(255, 214, 205, 190), Offset = 1 }
                }
            }
        });
        return curl;
    }

    private static Border BuildTable(DemoPaper paper)
    {
        string[] headers = paper.Kind switch
        {
            PaperKind.Sample => ["编号", "样品或试剂", "存放或库存"],
            PaperKind.Instrument => ["序号", "检查项目", "检查结果"],
            _ => ["编号", "记录项目", "观察结果"]
        };

        var rows = new StackPanel();
        for (var rowIndex = -1; rowIndex < paper.Rows.Length; rowIndex++)
        {
            var header = rowIndex < 0;
            var row = new Grid { Background = DemoView.Brush(header ? 0xF1F4F3u : 0xFFFFFFu) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(126) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4, GridUnitType.Star) });

            for (var column = 0; column < headers.Length; column++)
            {
                var cell = new Border
                {
                    BorderBrush = DemoView.Brush(0xD9E1E3),
                    BorderThickness = new Thickness(0, 0, column < headers.Length - 1 ? 1 : 0, rowIndex < paper.Rows.Length - 1 ? 1 : 0),
                    Padding = header ? new Thickness(13, 11, 13, 11) : new Thickness(4)
                };
                if (header)
                {
                    cell.Child = DemoView.Label(headers[column], 16, 0x354C58, FontWeights.SemiBold);
                }
                else
                {
                    var input = new TextBox
                    {
                        Text = paper.Rows[rowIndex][column],
                        FontSize = 17,
                        MinHeight = 43,
                        Padding = new Thickness(9, 9, 9, 7),
                        Background = DemoView.Brush(0xFFFFFF, 0),
                        BorderThickness = new Thickness(0),
                        CornerRadius = new CornerRadius(5)
                    };
                    AutomationProperties.SetName(input, $"第 {rowIndex + 1} 行 {headers[column]}");
                    cell.Child = input;
                }
                Grid.SetColumn(cell, column);
                row.Children.Add(cell);
            }
            rows.Children.Add(row);
        }
        return new Border
        {
            Child = rows,
            BorderBrush = DemoView.Brush(0xD9E1E3),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(0, 0, 0, 13)
        };
    }
}
