#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Text;

namespace LabArchive.DeskSpike;

internal sealed class DemoView : Grid
{
    internal const double SceneWidth = 1586;
    internal const double SceneHeight = 992;
    private static readonly SolidColorBrush Ink = Brush(0x213845);
    private static readonly SolidColorBrush Accent = Brush(0x244B5E);
    private readonly Dictionary<DeskSpot, Hotspot> _hotspots = [];
    private readonly List<DemoPaper> _recent = [DeskSamples.Papers[2], DeskSamples.Papers[3], DeskSamples.Papers[1],
        DeskSamples.Papers[0], DeskSamples.Papers[5]];
    private readonly List<(PaperKind? Kind, ToggleButton Button)> _chips = [];
    private readonly TextBox _search = new()
    {
        PlaceholderText = "搜索纸张",
        FontSize = 21,
        Width = 440,
        Height = 56,
        Padding = new Thickness(48, 12, 15, 10),
        CornerRadius = new CornerRadius(12),
        Background = Brush(0xFFFFFF, 246),
        BorderBrush = Brush(0xA8B8C2),
        Foreground = Ink,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _result = Label("", 20, 0x233843, FontWeights.SemiBold);
    private readonly DeskLight _light = new();
    private readonly Grid _overlay = new() { Visibility = Visibility.Collapsed, TabFocusNavigation = KeyboardNavigationMode.Cycle };
    private readonly Border _backdrop = new();
    private readonly Border _toast = new();
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Border _focusPill = new()
    {
        Child = Label("专注模式  ·  Esc 退出", 17, 0xFFFFFF, FontWeights.Medium),
        Background = Brush(0x18232C, 235),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(15, 9, 15, 10),
        Margin = new Thickness(72, 164, 0, 0),
        VerticalAlignment = VerticalAlignment.Top,
        HorizontalAlignment = HorizontalAlignment.Left,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed
    };
    private readonly Canvas _scene = new() { Width = SceneWidth, Height = SceneHeight };
    private IDeskPanel? _panel;
    private FrameworkElement? _panelElement;
    private Control? _returnFocus;
    private DeskSpot _selected = DeskSpot.Folder;
    private PaperKind? _filter;
    private bool _focused;
    private bool _closing;

    internal Grid DragRegion { get; } = new()
    {
        Height = 38,
        VerticalAlignment = VerticalAlignment.Top,
        Background = Brush(0x000000, 0)
    };

    internal DemoView()
    {
        Background = Brush(0x181E25);
        RequestedTheme = ElementTheme.Light;

        // One decode of the photo for the whole session; nothing redraws it per frame.
        var background = new Image
        {
            Source = new BitmapImage(new Uri("ms-appx:///Assets/lab-desk-bg.png")),
            Width = SceneWidth,
            Height = SceneHeight,
            Stretch = Stretch.Uniform,
            IsHitTestVisible = false
        };
        _scene.Children.Add(background);
        _scene.Children.Add(_light);

        foreach (var region in DeskRegion.All)
        {
            var hotspot = new Hotspot(region);
            hotspot.Click += (_, _) => ActivateHotspot(region.Spot);
            _hotspots.Add(region.Spot, hotspot);
            Place(_scene, hotspot, region.Bounds.X, region.Bounds.Y);
        }

        Place(_scene, BuildToolbar(), 72, 92);
        var chrome = new Grid { Width = SceneWidth, Height = SceneHeight };
        BuildOverlays(chrome);
        _scene.Children.Add(chrome);
        Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = _scene });
        Children.Add(DragRegion);

        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = _panel is not null || _focused;
            if (_panel is not null) ClosePanel();
            if (_focused) ToggleFocus();
        };
        KeyboardAccelerators.Add(escape);
        UpdateSearch();
    }

    private FrameworkElement BuildToolbar()
    {
        var toolbar = new Grid { Width = SceneWidth - 144, Height = 56, ColumnSpacing = 21 };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition());

        AutomationProperties.SetName(_search, "搜索纸张");
        _search.TextChanged += (_, _) => UpdateSearch();
        var searchBox = new Grid();
        searchBox.Children.Add(_search);
        searchBox.Children.Add(new FontIcon
        {
            Glyph = "\uE721",
            FontSize = 19,
            Foreground = Brush(0x416371),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(17, 0, 0, 0),
            IsHitTestVisible = false
        });
        toolbar.Children.Add(searchBox);

        var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 9 };
        AddChip(null, "全部");
        AddChip(PaperKind.Experiment, "实验记录");
        AddChip(PaperKind.Sample, "样品档案");
        AddChip(PaperKind.Instrument, "仪器日志");
        Grid.SetColumn(chips, 1);
        toolbar.Children.Add(chips);

        var count = new Border
        {
            Child = _result,
            Background = Brush(0xEDF2F5, 235),
            BorderBrush = Brush(0xAABAC4),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(16, 9, 16, 11),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        AutomationProperties.SetLiveSetting(_result, AutomationLiveSetting.Polite);
        Grid.SetColumn(count, 2);
        toolbar.Children.Add(count);
        return toolbar;

        void AddChip(PaperKind? kind, string name)
        {
            var button = new ToggleButton
            {
                Content = name,
                FontSize = 18,
                MinHeight = 46,
                MinWidth = 78,
                Padding = new Thickness(17, 5, 17, 7),
                CornerRadius = new CornerRadius(23),
                BorderThickness = new Thickness(1)
            };
            button.Resources["ToggleButtonBackgroundChecked"] = Accent;
            button.Resources["ToggleButtonBackgroundCheckedPointerOver"] = Brush(0x325D70);
            button.Resources["ToggleButtonBackgroundCheckedPressed"] = Brush(0x183949);
            button.Resources["ToggleButtonForegroundChecked"] = Brush(0xFFFFFF);
            button.Resources["ToggleButtonForegroundCheckedPointerOver"] = Brush(0xFFFFFF);
            button.Resources["ToggleButtonForegroundCheckedPressed"] = Brush(0xFFFFFF);
            button.Click += (_, _) => SetFilter(kind);
            _chips.Add((kind, button));
            chips.Children.Add(button);
        }
    }

    private void BuildOverlays(Grid chrome)
    {
        chrome.Children.Add(_focusPill);

        _backdrop.Tapped += (_, _) => ClosePanel();
        _overlay.Children.Add(_backdrop);
        chrome.Children.Add(_overlay);

        _toast.Child = Label("已保存（演示）", 20, 0xFFFFFF, FontWeights.SemiBold);
        _toast.Background = Brush(0x163D47);
        _toast.BorderBrush = Brush(0x709DA9);
        _toast.BorderThickness = new Thickness(1);
        _toast.CornerRadius = new CornerRadius(12);
        _toast.Padding = new Thickness(23, 11, 23, 13);
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.VerticalAlignment = VerticalAlignment.Bottom;
        _toast.Margin = new Thickness(0, 0, 0, 53);
        _toast.IsHitTestVisible = false;
        _toast.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_toast, AutomationLiveSetting.Polite);
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            _toast.Visibility = Visibility.Collapsed;
        };
        chrome.Children.Add(_toast);
    }

    private void SetFilter(PaperKind? kind)
    {
        _filter = kind;
        UpdateSearch();
    }

    private void UpdateSearch()
    {
        var query = _search.Text.Trim();
        var filtering = query.Length > 0 || _filter is not null;
        var matches = DeskSamples.Papers.Where(paper => Matches(paper, query)).ToList();
        _result.Text = $"{matches.Count} 张纸";
        var matchingSpots = matches.Select(paper => paper.Spot).ToHashSet();
        foreach (var (spot, hotspot) in _hotspots)
            hotspot.SetSearch(filtering && matchingSpots.Contains(spot));
        foreach (var (kind, button) in _chips)
        {
            button.IsChecked = kind == _filter;
            button.Background = kind == _filter ? Accent : Brush(0xF3F6F7, 231);
            button.BorderBrush = Brush(kind == _filter ? 0x244B5Eu : 0xA9B9C3u);
        }
        AimLight(filtering, matchingSpots);
    }

    /// The warm pool covers what the current state cares about; the rest of the desk falls dark.
    private void AimLight(bool filtering, HashSet<DeskSpot> matchingSpots)
    {
        var pools = new List<Rect>();
        if (filtering)
        {
            foreach (var spot in matchingSpots)
                pools.Add(Pad(_hotspots[spot].Region.Bounds, 26));
        }
        if (_focused)
            pools.Add(Pad(_hotspots[_selected].Region.Bounds, 34));
        _light.Aim(pools);
    }

    private static Rect Pad(Rect bounds, double amount) =>
        new(bounds.X - amount, bounds.Y - amount, bounds.Width + amount * 2, bounds.Height + amount * 2);

    private bool Matches(DemoPaper paper, string query) => (_filter is null || paper.Kind == _filter) && paper.Matches(query);

    private void ActivateHotspot(DeskSpot spot)
    {
        if (spot == DeskSpot.Lamp)
        {
            ToggleFocus();
            return;
        }
        _selected = spot;
        UpdateFocus();
        _returnFocus = _hotspots[spot];
        switch (spot)
        {
            case DeskSpot.Drawer:
                int[] representativePapers = [0, 1, 2, 3, 5];
                var drawer = new DrawerPanel(folder => OpenSheet(DeskSamples.Papers[representativePapers[folder]]), ClosePanel)
                {
                    VerticalAlignment = VerticalAlignment.Top,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(DrawerPanel.MouthLeft, DrawerPanel.MouthTop, 0, 0)
                };
                ShowPanel(drawer, drawer.CloseButton, 70, spot);
                break;
            case DeskSpot.Notebook:
                var recent = new RecentPanel(_recent, OpenSheet, ClosePanel)
                {
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 0, 65, 162)
                };
                ShowPanel(recent, recent.CloseButton, 85, spot);
                break;
            case DeskSpot.Shelf:
                OpenGroups();
                break;
            default:
                var papers = DeskSamples.Papers.Where(paper => paper.Spot == spot);
                OpenSheet(papers.FirstOrDefault(paper => Matches(paper, _search.Text.Trim())) ?? papers.First(), spot);
                break;
        }
    }

    private void OpenGroups()
    {
        var rows = Enum.GetValues<PaperKind>().Select(kind => new DeskListRow("\uE8F1", DeskSamples.Category(kind),
            $"{DeskSamples.Papers.Count(paper => paper.Kind == kind)} 张", () =>
            {
                SetFilter(kind);
                ClosePanel();
            }));
        var groups = new DeskListPanel("资料分组", null, 408, rows, ClosePanel)
        {
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 260, 0, 0)
        };
        ShowPanel(groups, groups.CloseButton, 85, DeskSpot.Shelf);
    }

    private void OpenSheet(DemoPaper paper) => OpenSheet(paper, paper.Spot);

    private void OpenSheet(DemoPaper paper, DeskSpot origin)
    {
        _selected = paper.Spot;
        UpdateFocus();
        _recent.Remove(paper);
        _recent.Insert(0, paper);
        if (_recent.Count > 5) _recent.RemoveAt(5);

        var editor = new SheetEditor(paper)
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 96, 0, 0)
        };
        editor.CancelRequested += ClosePanel;
        editor.SaveRequested += () =>
        {
            ClosePanel();
            _toast.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        };
        ShowPanel(editor, editor.CancelButton, 96, origin);
    }

    private void ShowPanel(FrameworkElement panel, Control focus, byte dim, DeskSpot origin)
    {
        if (_panelElement is not null) _overlay.Children.Remove(_panelElement);
        _toastTimer.Stop();
        _toast.Visibility = Visibility.Collapsed;
        _backdrop.Background = Brush(0x111A23, dim);
        _panel = (IDeskPanel)panel;
        _panelElement = panel;
        _closing = false;
        _overlay.Visibility = Visibility.Visible;
        panel.Loaded += (_, _) =>
        {
            // The origin is where the clicked object sits, expressed in the panel's own space.
            var topLeft = panel.TransformToVisual(_scene).TransformPoint(new Point(0, 0));
            var bounds = _hotspots[origin].Region.Bounds;
            var point = new Point(bounds.X + bounds.Width / 2 - topLeft.X, bounds.Y + bounds.Height / 2 - topLeft.Y);
            _panel?.Open(point);
            focus.Focus(FocusState.Programmatic);
        };
        _overlay.Children.Add(panel);
    }

    private void ClosePanel()
    {
        if (_panel is null || _closing) return;
        var panel = _panel;
        var element = _panelElement!;
        _panel = null;
        _panelElement = null;
        _closing = true;
        _returnFocus?.Focus(FocusState.Programmatic);
        _returnFocus = null;
        panel.Close(() =>
        {
            _overlay.Children.Remove(element);
            if (_panel is null) _overlay.Visibility = Visibility.Collapsed;
            _closing = false;
        });
    }

    private void ToggleFocus()
    {
        _focused = !_focused;
        UpdateFocus();
    }

    private void UpdateFocus()
    {
        _focusPill.Visibility = _focused ? Visibility.Visible : Visibility.Collapsed;
        UpdateSearch();
    }

    private static void Place(Canvas scene, FrameworkElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        scene.Children.Add(element);
    }

    internal static TextBlock Label(string text, double size, uint rgb, FontWeight? weight = null) =>
        new() { Text = text, FontSize = size, Foreground = Brush(rgb), FontWeight = weight ?? FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center };

    internal static Button ActionButton(string label, bool primary = false) =>
        new()
        {
            Content = label,
            FontSize = 17,
            MinHeight = 42,
            Padding = new Thickness(17, 6, 17, 8),
            CornerRadius = new CornerRadius(8),
            Background = primary ? Accent : Brush(0xFFFFFF),
            Foreground = primary ? Brush(0xFFFFFF) : Ink,
            BorderBrush = Brush(primary ? 0x244B5Eu : 0xC7D5DAu)
        };

    internal static SolidColorBrush Brush(uint rgb, byte alpha = 255) =>
        new(Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
}
