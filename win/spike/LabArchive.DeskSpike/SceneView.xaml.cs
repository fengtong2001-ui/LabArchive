using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Microsoft.UI.Input;

namespace LabArchive.DeskSpike;

public sealed partial class SceneView : UserControl
{
    private const double WorldWidth = 1300;
    private const double WorldHeight = 670;
    private readonly SceneModel _model = new();
    private readonly List<ItemView> _items = [];
    private readonly List<ItemView> _stressItems = [];
    private readonly Dictionary<Folder, ItemView[]> _folderPapers = [];
    private readonly HashSet<Folder> _movingFolders = [];
    private double _fit = 1;
    private double _zoom = 1;
    private double _panX;
    private double _panY;
    private int _top = 40;
    private bool _stress;
    private bool _windowActive;
    private uint? _pointerId;
    private Point _pointerStart;
    private Point _paperStart;
    private Point _panStart;
    private ItemView? _pressedItem;
    private bool _moved;
    private ItemView? _lastClickedPaper;
    private Point _lastClickPoint;
    private long _lastClickTime;
    private TimeSpan? _rateStart;
    private TimeSpan _lastFrame;
    private int _frames;

    public SceneView()
    {
        InitializeComponent();

        foreach (var paper in _model.LoosePapers)
        {
            Add(new ItemView(paper, compact: false), 10);
        }

        foreach (var folder in _model.Folders)
        {
            Add(new ItemView(folder), 20);
            _folderPapers[folder] = folder.Papers.Select((paper, index) =>
            {
                var view = new ItemView(paper, compact: false) { Visibility = Visibility.Collapsed };
                view.Place(StackPosition(folder, index), 0);
                Add(view, 19);
                return view;
            }).ToArray();
        }

        Editor.Closed += () =>
        {
            foreach (var item in _items)
            {
                item.RefreshText();
            }

            ApplySearch();
            Focus(FocusState.Programmatic);
        };

        UpdateStatus();
    }

    internal void SetWindowActive(bool active)
    {
        if (_windowActive == active)
        {
            return;
        }

        _windowActive = active;
        if (active)
        {
            CompositionTarget.Rendering += CountFrame;
        }
        else
        {
            CompositionTarget.Rendering -= CountFrame;
            _rateStart = null;
            _frames = 0;
        }
    }

    private void CountFrame(object? sender, object args)
    {
        var time = ((RenderingEventArgs)args).RenderingTime;
        if (_rateStart is null)
        {
            _rateStart = time;
            _lastFrame = time;
            return;
        }

        if (time == _lastFrame)
        {
            return;
        }

        _lastFrame = time;
        _frames++;
        var elapsed = (time - _rateStart.Value).TotalSeconds;
        if (elapsed >= 1)
        {
            FrameRate.Text = $"{_frames / elapsed:0} FPS";
            _rateStart = time;
            _frames = 0;
        }
    }

    private void Add(ItemView item, int layer)
    {
        Canvas.SetZIndex(item, layer);
        Items.Children.Add(item);
        _items.Add(item);
    }

    private void ViewportResized(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        var height = args.NewSize.Height;
        Viewport.Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) };
        Search.Width = Math.Clamp(width - 450, 92, 240);
        _fit = Math.Max(0.05, Math.Min(width / (WorldWidth + 88), height / (WorldHeight + 14)));
        ApplyCamera();
    }

    private void ApplyCamera()
    {
        var scale = _fit * _zoom;
        Camera.ScaleX = scale;
        Camera.ScaleY = scale;
        Camera.TranslateX = CenterX(scale) + _panX;
        Camera.TranslateY = CenterY(scale) + _panY;
    }

    private double CenterX(double scale) => (Viewport.ActualWidth - WorldWidth * scale) / 2;
    private double CenterY(double scale) => (Viewport.ActualHeight - WorldHeight * scale) / 2;

    private void ZoomPointer(object sender, PointerRoutedEventArgs args)
    {
        if (_pointerId is not null)
        {
            return;
        }

        var point = args.GetCurrentPoint(Viewport);
        var previousScale = _fit * _zoom;
        _zoom = Math.Clamp(_zoom * Math.Pow(1.12, point.Properties.MouseWheelDelta / 120.0), 0.6, 2);
        var updatedScale = _fit * _zoom;
        var factor = updatedScale / previousScale;
        _panX = point.Position.X - (point.Position.X - Camera.TranslateX) * factor - CenterX(updatedScale);
        _panY = point.Position.Y - (point.Position.Y - Camera.TranslateY) * factor - CenterY(updatedScale);
        ApplyCamera();
        UpdateStatus();
        args.Handled = true;
    }

    private void BeginPointer(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(Viewport);
        if (_pointerId is not null || !point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (!Viewport.CapturePointer(args.Pointer))
        {
            return;
        }

        Focus(FocusState.Programmatic);
        _pointerId = args.Pointer.PointerId;
        _pointerStart = point.Position;
        _panStart = new Point(_panX, _panY);
        _pressedItem = FindItem(args.OriginalSource as DependencyObject);
        _paperStart = _pressedItem?.Paper?.Position ?? default;
        _moved = false;
        args.Handled = true;
    }

    private static ItemView? FindItem(DependencyObject? target)
    {
        while (target is not null && target is not ItemView)
        {
            target = VisualTreeHelper.GetParent(target);
        }

        return target as ItemView;
    }

    private void MovePointer(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(Viewport).Position;
        if (_pointerId is null)
        {
            UpdateParallax(point);
            return;
        }

        if (_pointerId != args.Pointer.PointerId)
        {
            return;
        }

        var deltaX = point.X - _pointerStart.X;
        var deltaY = point.Y - _pointerStart.Y;
        if (!_moved && deltaX * deltaX + deltaY * deltaY < 16)
        {
            return;
        }

        if (!_moved && _pressedItem?.Paper is not null)
        {
            Canvas.SetZIndex(_pressedItem, ++_top);
            _pressedItem.SetLifted(true);
        }

        _moved = true;
        if (_pressedItem?.Paper is Paper paper)
        {
            var scale = _fit * _zoom;
            paper.Position = new Point(_paperStart.X + deltaX / scale, _paperStart.Y + deltaY / scale);
            _pressedItem.Place(paper.Position, paper.Angle);
        }
        else if (_pressedItem is null)
        {
            _panX = _panStart.X + deltaX;
            _panY = _panStart.Y + deltaY;
            ApplyCamera();
        }
    }

    private void EndPointer(object sender, PointerRoutedEventArgs args)
    {
        if (_pointerId != args.Pointer.PointerId)
        {
            return;
        }

        var item = _pressedItem;
        var point = args.GetCurrentPoint(Viewport).Position;
        var clicked = !_moved;
        FinishPointer(args);
        if (!clicked || item?.Paper is null)
        {
            _lastClickedPaper = null;
        }

        if (clicked && item?.Folder is Folder folder)
        {
            ToggleFolder(folder, item);
        }
        else if (clicked && item?.Paper is Paper paper)
        {
            var now = Environment.TickCount64;
            if (item == _lastClickedPaper && now - _lastClickTime <= GetDoubleClickTime()
                && Math.Abs(point.X - _lastClickPoint.X) <= 5 && Math.Abs(point.Y - _lastClickPoint.Y) <= 5)
            {
                _lastClickedPaper = null;
                ResetParallax();
                Editor.Open(paper);
            }
            else
            {
                _lastClickedPaper = item;
                _lastClickPoint = point;
                _lastClickTime = now;
            }
        }

        args.Handled = true;
    }

    private void CancelPointer(object sender, PointerRoutedEventArgs args)
    {
        if (_pointerId == args.Pointer.PointerId)
        {
            FinishPointer(args);
            _lastClickedPaper = null;
            ResetParallax();
        }
    }

    private void FinishPointer(PointerRoutedEventArgs args)
    {
        if (_moved && _pressedItem?.Paper is not null)
        {
            _pressedItem.SetLifted(false);
        }

        _pressedItem = null;
        _pointerId = null;
        Viewport.ReleasePointerCapture(args.Pointer);
    }

    private void ExitPointer(object sender, PointerRoutedEventArgs args)
    {
        if (_pointerId is null)
        {
            ResetParallax();
        }
    }

    private void UpdateParallax(Point point)
    {
        var x = (float)(2 * point.X / Math.Max(1, Viewport.ActualWidth) - 1);
        var y = (float)(2 * point.Y / Math.Max(1, Viewport.ActualHeight) - 1);
        var direction = new Vector3(Math.Clamp(x, -1, 1), Math.Clamp(y, -1, 1), 0);
        var scale = (float)(_fit * _zoom);
        Backdrop.Translation = -2 * direction;
        Desk.Translation = direction * (2 / scale);
        Items.Translation = direction * (4 / scale);
    }

    private void ResetParallax()
    {
        Backdrop.Translation = Vector3.Zero;
        Desk.Translation = Vector3.Zero;
        Items.Translation = Vector3.Zero;
    }

    private void ToggleFolder(Folder folder, ItemView cover)
    {
        if (!_movingFolders.Add(folder))
        {
            return;
        }

        folder.IsOpen = !folder.IsOpen;
        cover.RefreshFolder();
        var papers = _folderPapers[folder];
        var pending = papers.Length;
        for (var index = 0; index < papers.Length; index++)
        {
            var item = papers[index];
            var paper = item.Paper!;
            var slot = folder.IsOpen ? index : papers.Length - 1 - index;
            Canvas.SetZIndex(item, ++_top);
            item.Fan(folder.IsOpen ? paper.Position : StackPosition(folder, index),
                folder.IsOpen ? paper.Angle : 0, folder.IsOpen, slot * 40,
                () =>
                {
                    if (--pending == 0)
                    {
                        _movingFolders.Remove(folder);
                    }
                });
        }

        Canvas.SetZIndex(cover, ++_top);
    }

    private static Point StackPosition(Folder folder, int index) =>
        new(folder.Position.X + 21 + index, folder.Position.Y - 4 + index);

    private void SearchChanged(object sender, TextChangedEventArgs args) => ApplySearch();

    private void ApplySearch()
    {
        var query = Search.Text.Trim();
        foreach (var item in _items)
        {
            item.SetSearch(query);
        }
    }

    private void StressChanged(object sender, RoutedEventArgs args)
    {
        _stress = StressToggle.IsChecked == true;
        if (_stress && _stressItems.Count == 0)
        {
            foreach (var paper in _model.CreateStressPapers())
            {
                var item = new ItemView(paper, compact: true);
                // The compact samples remain behind the full-size desk items.
                Add(item, 5);
                _stressItems.Add(item);
            }
        }

        foreach (var item in _stressItems)
        {
            item.Visibility = _stress ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_stress)
        {
            foreach (var cover in _items.Where(item => item.Folder is { IsOpen: false }))
            {
                ToggleFolder(cover.Folder!, cover);
            }
        }

        ApplySearch();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var count = _stress ? SceneModel.TotalStressPaperCount : SceneModel.PaperCount;
        Status.Text = $"{count} 张纸 · {_zoom:P0}";
    }

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();
}
