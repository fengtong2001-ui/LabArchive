using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using LabArchive.Scene;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Visual = Microsoft.UI.Composition.Visual;

namespace LabArchive.StackDemo;

/// <summary>
/// Placeholder paper-pile prototype: a clean background plate plus the LabArchive.Scene kernel.
/// The scene is laid out in world coordinates inside a canvas that carries the 60 degree desk
/// projection, so every object keeps its world rotation and can be animated through Composition.
/// Pointer input never relies on XAML hit testing: <see cref="SceneHitTester"/> decides with the
/// rotated polygons of the kernel objects.
/// </summary>
internal sealed class StackStage : Grid
{
    public const double SceneWidth = SceneCanvas.DesignWidth;

    public const double SceneHeight = SceneCanvas.DesignHeight;

    private const double DragThreshold = 6.0;
    private const double HoverLift = 4.0;
    private const double PressLift = 2.0;
    private const double DragLift = 12.0;
    private const double FanDurationMs = 200.0;
    private const double FanStaggerMs = 40.0;
    private const double LiftDurationMs = 140.0;
    private const double SettleDurationMs = 200.0;
    private const double MergeDurationMs = 220.0;
    private const double RingDurationMs = 160.0;
    private const double ShadowShiftX = 5.0;
    private const double ShadowShiftDown = 9.0;
    private const double DeskMinY = 130.0;
    private const double DeskMaxY = 1250.0;
    private const double FanSheetScale = 0.86;
    private const double LabelWidth = 118.0;
    private const double LabelHeight = 40.0;

    private static readonly Color PaperFill = Color.FromArgb(255, 247, 242, 231);
    private static readonly Color PaperEdge = Color.FromArgb(255, 214, 203, 184);
    private static readonly Color PaperLine = Color.FromArgb(255, 226, 218, 201);
    private static readonly Color FolderGrey = Color.FromArgb(255, 143, 152, 160);
    private static readonly Color FolderKraft = Color.FromArgb(255, 198, 166, 123);
    private static readonly Color DropAccent = Color.FromArgb(255, 242, 165, 58);
    private static readonly Color LabelInk = Color.FromArgb(255, 33, 56, 69);

    private static readonly Vec2[] SpawnSlots =
    [
        new Vec2(1790, 430),
        new Vec2(1900, 400),
        new Vec2(1700, 370),
        new Vec2(1850, 340),
        new Vec2(1740, 300),
        new Vec2(1930, 260),
    ];

    private static readonly double[] SpawnRotations = [-6.0, 5.0, -11.0, 9.0, -3.0, 12.0];

    private readonly Canvas _stage = new() { Width = SceneWidth, Height = SceneHeight, IsHitTestVisible = false };
    private readonly Canvas _world = new() { Width = SceneWidth, Height = SceneHeight, IsHitTestVisible = false };
    private readonly Canvas _overlay = new() { Width = SceneWidth, Height = SceneHeight, IsHitTestVisible = false };
    private readonly ScaleTransform _scale = new();
    private readonly TranslateTransform _translate = new();

    private readonly List<StackItem> _stacks = [];
    private readonly List<LooseItem> _loose = [];
    private readonly Dictionary<string, StackItem> _fanOwner = [];

    private SceneDocument _document = new();
    private Compositor? _compositor;
    private CompositionEasingFunction? _easeOut;

    private DragKind _drag = DragKind.None;
    private bool _pressActive;
    private bool _posesDirty;
    private Vec2 _pressCanvas;
    private Vec2 _grabOffset;
    private SceneObject? _pressTarget;
    private StackItem? _dragStack;
    private LooseItem? _dragLoose;
    private StackItem? _dropTarget;
    private StackItem? _hoverStack;
    private LooseItem? _hoverLoose;
    private int _spawnIndex;
    private int _nextSheetId = 10;
    private int _nextFanId;
    private double _nextLooseZ = 10.0;

    public StackStage()
    {
        Background = new SolidColorBrush(Color.FromArgb(255, 24, 30, 37));

        var plate = new Image
        {
            Source = new BitmapImage(new Uri("ms-appx:///Assets/lab-desk-clean-plate.png")),
            Width = SceneWidth,
            Height = SceneHeight,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
        };
        _stage.Children.Add(plate);

        // World space is y-up; this matrix is DeskProjection.Project for z = 0.
        _world.RenderTransform = new MatrixTransform
        {
            Matrix = new Matrix(1, 0, 0, -DeskProjection.DepthScale, 0, DeskProjection.Horizon),
        };
        _stage.Children.Add(_world);
        _stage.Children.Add(_overlay);

        var fit = new TransformGroup();
        fit.Children.Add(_scale);
        fit.Children.Add(_translate);
        _stage.RenderTransform = fit;
        _stage.RenderTransformOrigin = new Point(0, 0);
        Children.Add(_stage);

        SizeChanged += OnStageSizeChanged;
        _world.LayoutUpdated += OnWorldLayoutUpdated;
        Loaded += OnLoaded;
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerExited += OnPointerExited;
        PointerCaptureLost += OnPointerCaptureLost;
    }

    private Compositor Compositor => _compositor ?? throw new InvalidOperationException("The stage is not loaded yet.");

    private CompositionEasingFunction EaseOut => _easeOut ?? throw new InvalidOperationException("The stage is not loaded yet.");

    public bool IsReady => _compositor is not null;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_compositor is not null) return;
        _compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;
        _easeOut = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1.0f), new Vector2(0.3f, 1.0f));
        Reset();
    }

    // ---------------------------------------------------------------- scene

    public void Reset()
    {
        if (_compositor is null) return;

        _world.Children.Clear();
        _overlay.Children.Clear();
        _stacks.Clear();
        _loose.Clear();
        _fanOwner.Clear();
        _document = new SceneDocument { Name = "占位纸堆原型" };
        _drag = DragKind.None;
        _pressActive = false;
        _pressTarget = null;
        _dragStack = null;
        _dragLoose = null;
        _dropTarget = null;
        _hoverStack = null;
        _hoverLoose = null;
        _spawnIndex = 0;
        _nextSheetId = 10;
        _nextFanId = 0;
        _nextLooseZ = 10.0;

        AddStack("stack-a", "A 堆", new Vec2(900, 427), 6, 4.0, FolderGrey);
        AddStack("stack-b", "B 堆", new Vec2(1400, 416), 4, -5.0, FolderKraft);
        AddLoose("sheet-1", "散纸 1", new Vec2(1770, 430), -8.0, SheetVariant.CurledCorner, 4, animate: false);
        AddLoose("sheet-2", "散纸 2", new Vec2(1900, 381), 7.0, SheetVariant.Creased, 8, animate: false);
        AddLoose("sheet-3", "散纸 3", new Vec2(1800, 312), 12.0, SheetVariant.Flat, 4, animate: false);
    }

    private void AddStack(string id, string label, Vec2 position, int count, double rotation, Color color)
    {
        var stack = new FolderStack(id, label, position, count) { Rotation = rotation };
        _document.Objects.Add(stack);

        PaperVisual card = CreateCard(stack.Size, color, Darken(color, 0.7), stack.Thickness, folder: true);

        // The drop-target outline lives in the overlay layer so a dragged sheet never hides it.
        var ring = new Polygon
        {
            Stroke = new SolidColorBrush(DropAccent),
            StrokeThickness = 9,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = new SolidColorBrush(Color.FromArgb(40, 242, 165, 58)),
            IsHitTestVisible = false,
        };
        _overlay.Children.Add(ring);
        Visual ringVisual = ElementCompositionPreview.GetElementVisual(ring);
        ringVisual.Opacity = 0f;

        var text = new TextBlock
        {
            FontSize = 22,
            Foreground = new SolidColorBrush(LabelInk),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        var pill = new Border
        {
            Child = text,
            Width = LabelWidth,
            Height = LabelHeight,
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(238, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 170, 186, 196)),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
        };
        _overlay.Children.Add(pill);

        var item = new StackItem
        {
            Stack = stack,
            Card = card,
            Ring = ringVisual,
            RingShape = ring,
            LabelPill = pill,
            LabelText = text,
        };
        _stacks.Add(item);

        SetPose(card, stack.Position, stack.Rotation, 0);
        SyncFan(item, animate: false, durationMs: 0, staggerMs: 0);
        UpdateLabel(item);
    }

    private LooseItem AddLoose(string id, string label, Vec2 position, double rotation, SheetVariant variant, int thickness, bool animate)
    {
        var sheet = new Sheet(id, label, position, rotation, variant, thickness)
        {
            Layer = SceneLayer.PropsNear,
            Z = _nextLooseZ++,
        };
        _document.Objects.Add(sheet);

        PaperVisual visual = CreateCard(sheet.Size, PaperFill, PaperEdge, sheet.Thickness, folder: false);
        var item = new LooseItem { Sheet = sheet, Visual = visual };
        _loose.Add(item);

        SetPose(visual, sheet.Position, sheet.Rotation, 0);
        if (animate)
        {
            SetOpacity(visual, 0f);
            visual.Comp.Scale = new Vector3(0.86f, 0.86f, 1f);
            AnimateOpacity(visual, 1f, SettleDurationMs, 0);
            AnimateScale(visual, 0.86f, 1f, SettleDurationMs, 0);
        }

        return item;
    }

    /// <summary>Adds a sheet to the hovered pile, or drops a new loose sheet on the desk.</summary>
    public void AddSheet()
    {
        if (_compositor is null) return;

        if (_hoverStack is not null)
        {
            _hoverStack.Stack.Count += 1;
            SyncFan(_hoverStack, animate: true, durationMs: FanDurationMs, staggerMs: FanStaggerMs);
            UpdateLabel(_hoverStack);
            return;
        }

        Vec2 slot = SpawnSlots[_spawnIndex % SpawnSlots.Length];
        double rotation = SpawnRotations[_spawnIndex % SpawnRotations.Length];
        _spawnIndex++;
        int id = _nextSheetId++;
        AddLoose($"sheet-{id}", $"散纸 {id}", slot, rotation, SheetVariant.Flat, 4, animate: true);
    }

    public string DescribeState()
    {
        string stacks = string.Join(", ", _stacks.Select(item => $"{item.Stack.Id}={item.Stack.Count}/{item.Stack.State}"));
        return $"{stacks} | loose={_loose.Count} | objects={_document.Objects.Count}";
    }

    /// <summary>Id of the top-most fanned sheet of a pile, used by the capture script.</summary>
    public string? TopFanId(string stackId)
    {
        StackItem? item = _stacks.FirstOrDefault(candidate => candidate.Stack.Id == stackId);
        return item is null || item.Fans.Count == 0 ? null : item.Fans[^1].Sheet.Id;
    }

    /// <summary>Canvas position of the centre of a scene object, used by the capture script.</summary>
    public Vec2 CanvasCenterOf(string objectId)
    {
        SceneObject? target = _document.Objects.FirstOrDefault(item => item.Id == objectId);
        if (target is null) return Vec2.Zero;
        return DeskProjection.Project(new Vec3(target.Position.X, target.Position.Y, 0));
    }

    /// <summary>Canvas position of a normalized corner of a scene object, used by the capture script.</summary>
    public Vec2 CanvasCornerOf(string objectId, double normalizedX, double normalizedY)
    {
        SceneObject? target = _document.Objects.FirstOrDefault(item => item.Id == objectId);
        if (target is null) return Vec2.Zero;
        Vec2 world = target.Bounds.LocalPoint(normalizedX, normalizedY);
        return DeskProjection.Project(new Vec3(world.X, world.Y, 0));
    }

    // ---------------------------------------------------------------- input

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        CapturePointer(e.Pointer);
        SimulatePress(ToCanvas(point.Position));
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(this);
        SimulateMove(ToCanvas(point.Position), point.Properties.IsLeftButtonPressed);
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        SimulateRelease(ToCanvas(e.GetCurrentPoint(this).Position));
        ReleasePointerCapture(e.Pointer);
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressActive) ClearHover();
    }

    private void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_pressActive) SimulateRelease(ToCanvas(e.GetCurrentPoint(this).Position));
    }

    public void SimulatePress(Vec2 canvas)
    {
        Vec2 world = ToWorld(canvas);
        SceneObject? target = SceneHitTester.HitTest(_document.Objects, world)?.Target;

        ClearHover();
        _pressActive = true;
        _pressCanvas = canvas;
        _pressTarget = target;
        _drag = DragKind.None;
        SetLift(target, PressLift, animate: true);
    }

    public void SimulateMove(Vec2 canvas, bool pressed)
    {
        if (pressed && _pressActive)
        {
            if (_drag == DragKind.None && _pressTarget is not null &&
                Vec2.Distance(canvas, _pressCanvas) > DragThreshold)
            {
                BeginDrag();
            }

            if (_drag != DragKind.None) ContinueDrag(canvas);
            return;
        }

        if (pressed) return;
        UpdateHover(canvas);
    }

    public void SimulateRelease(Vec2 canvas)
    {
        if (!_pressActive) return;
        _pressActive = false;

        SceneObject? target = _pressTarget;
        _pressTarget = null;
        DragKind kind = _drag;
        _drag = DragKind.None;

        if (kind == DragKind.None)
        {
            // A press without movement is a click: the pile cycles closed -> half -> open.
            StackItem? owner = target is null ? null : StackOf(target);
            if (owner is not null)
            {
                CycleState(owner);
                SetStackLift(owner, HoverLift, animate: true);
            }
            else if (target is not null && LooseOf(target) is { } clicked)
            {
                SetLooseLift(clicked, HoverLift, animate: true);
            }

            return;
        }

        if (kind == DragKind.Stack && _dragStack is not null)
        {
            StackItem item = _dragStack;
            _dragStack = null;
            SetStackLift(item, HoverLift, animate: true);
            return;
        }

        if (kind == DragKind.Loose && _dragLoose is not null)
        {
            LooseItem loose = _dragLoose;
            _dragLoose = null;
            StackItem? dropTarget = _dropTarget;
            SetDropTarget(null);
            if (dropTarget is not null) MergeInto(dropTarget, loose);
            else LandLoose(loose);
        }
    }

    private void BeginDrag()
    {
        SceneObject target = _pressTarget!;
        _grabOffset = target.Position - ToWorld(_pressCanvas);

        StackItem? owner = StackOf(target);
        if (owner is not null && target is Sheet fanSheet)
        {
            // Pull one sheet out of the fanned pile; the pile loses a sheet.
            _dragLoose = DetachFanSheet(owner, fanSheet);
            _drag = DragKind.Loose;
        }
        else if (target is Sheet && LooseOf(target) is { } loose)
        {
            _dragLoose = loose;
            BringToFront(loose.Visual);
            _drag = DragKind.Loose;
        }
        else if (owner is not null)
        {
            _dragStack = owner;
            _drag = DragKind.Stack;
        }

        if (_drag == DragKind.Loose && _dragLoose is not null)
        {
            SetLooseLift(_dragLoose, DragLift, animate: true);
        }
        else if (_drag == DragKind.Stack && _dragStack is not null)
        {
            SetStackLift(_dragStack, DragLift, animate: true);
        }
    }

    private void ContinueDrag(Vec2 canvas)
    {
        Vec2 world = ToWorld(canvas) + _grabOffset;

        if (_drag == DragKind.Stack && _dragStack is not null)
        {
            StackItem item = _dragStack;
            item.Stack.Position = ClampToDesk(world, item.Stack.Size);
            RefreshStack(item, animate: false, durationMs: 0);
            return;
        }

        if (_drag == DragKind.Loose && _dragLoose is not null)
        {
            LooseItem loose = _dragLoose;
            loose.Sheet.Position = ClampToDesk(world, loose.Sheet.Size);
            SetPose(loose.Visual, loose.Sheet.Position, loose.Sheet.Rotation, loose.Lift);
            SetDropTarget(FindStackAt(loose.Sheet.Position));
        }
    }

    private void UpdateHover(Vec2 canvas)
    {
        Vec2 world = ToWorld(canvas);
        SceneObject? target = SceneHitTester.HitTest(_document.Objects, world)?.Target;
        StackItem? stack = target is null ? null : StackOf(target);
        LooseItem? loose = stack is null && target is Sheet sheet ? LooseOf(sheet) : null;

        if (ReferenceEquals(stack, _hoverStack) && ReferenceEquals(loose, _hoverLoose)) return;

        if (_hoverStack is not null) SetStackLift(_hoverStack, 0, animate: true);
        if (_hoverLoose is not null) SetLooseLift(_hoverLoose, 0, animate: true);
        _hoverStack = stack;
        _hoverLoose = loose;
        if (stack is not null) SetStackLift(stack, HoverLift, animate: true);
        if (loose is not null) SetLooseLift(loose, HoverLift, animate: true);
    }

    public void ClearHover()
    {
        if (_hoverStack is not null) SetStackLift(_hoverStack, 0, animate: true);
        if (_hoverLoose is not null) SetLooseLift(_hoverLoose, 0, animate: true);
        _hoverStack = null;
        _hoverLoose = null;
    }

    // ---------------------------------------------------------------- stacks

    private void CycleState(StackItem item)
    {
        item.Stack.State = item.Stack.State switch
        {
            FolderStackState.Closed => FolderStackState.Half,
            FolderStackState.Half => FolderStackState.Open,
            _ => FolderStackState.Closed,
        };
        SyncFan(item, animate: true, durationMs: FanDurationMs, staggerMs: FanStaggerMs);
        UpdateLabel(item);
    }

    private void SyncFan(StackItem item, bool animate, double durationMs, double staggerMs)
    {
        FolderStack stack = item.Stack;
        double spread = SpreadOf(stack.State);
        int visible = stack.VisibleFanSheets;
        bool fanned = stack.State != FolderStackState.Closed;
        EnsureFanSlots(item, visible);

        IReadOnlyList<double> angles = stack.FanAngles;
        Vec2 pivot = stack.LeftRearCorner;
        Vec2 center = stack.Bounds.Center;

        for (int index = 0; index < item.Fans.Count; index++)
        {
            FanSheet fan = item.Fans[index];
            bool active = index < visible;
            double angle = active ? angles[index] * spread : 0.0;
            Vec2 position = pivot + (center - pivot).Rotate(angle);
            double rotation = stack.Rotation + angle;

            fan.Sheet.Position = position;
            fan.Sheet.Rotation = rotation;
            fan.Sheet.Visible = active && fanned;

            double delay = staggerMs <= 0
                ? 0
                : staggerMs * (fanned ? index : Math.Max(0, visible - 1 - index));
            float opacity = fan.Sheet.Visible ? 1f : 0f;

            if (animate)
            {
                AnimatePose(fan.Visual, position, rotation, item.Lift, durationMs, delay);
                AnimateOpacity(fan.Visual, opacity, durationMs, delay);
            }
            else
            {
                SetPose(fan.Visual, position, rotation, item.Lift);
                SetOpacity(fan.Visual, opacity);
            }
        }
    }

    private void EnsureFanSlots(StackItem item, int visible)
    {
        while (item.Fans.Count < visible)
        {
            var sheet = new Sheet($"{item.Stack.Id}-fan-{_nextFanId++}", null, item.Stack.Position)
            {
                Size = item.Stack.Size * FanSheetScale,
                Layer = SceneLayer.Stacks,
                Z = item.Stack.Z + 1 + item.Fans.Count,
                Visible = false,
            };
            _document.Objects.Add(sheet);

            PaperVisual visual = CreateCard(sheet.Size, PaperFill, PaperEdge, sheet.Thickness, folder: false);
            InsertAbove(visual.Root, item.Fans.Count > 0 ? item.Fans[^1].Visual.Root : item.Card.Root);
            visual.Opacity = 0f;
            visual.Comp.Opacity = 0f;
            SetPose(visual, item.Stack.Position, item.Stack.Rotation, item.Lift);

            item.Fans.Add(new FanSheet { Sheet = sheet, Visual = visual });
            _fanOwner[sheet.Id] = item;
        }
    }

    private LooseItem DetachFanSheet(StackItem owner, Sheet fanSheet)
    {
        int index = owner.Fans.FindIndex(fan => fan.Sheet == fanSheet);
        FanSheet entry = owner.Fans[index];
        owner.Fans.RemoveAt(index);
        _fanOwner.Remove(fanSheet.Id);
        owner.Stack.Count = Math.Max(0, owner.Stack.Count - 1);

        fanSheet.Layer = SceneLayer.PropsNear;
        fanSheet.Z = _nextLooseZ++;

        var loose = new LooseItem { Sheet = fanSheet, Visual = entry.Visual };
        _loose.Add(loose);
        BringToFront(entry.Visual);

        SyncFan(owner, animate: true, durationMs: FanDurationMs, staggerMs: FanStaggerMs);
        UpdateLabel(owner);
        return loose;
    }

    private void MergeInto(StackItem item, LooseItem loose)
    {
        _loose.Remove(loose);
        _document.Objects.Remove(loose.Sheet);
        item.Stack.Count += 1;
        SyncFan(item, animate: true, durationMs: FanDurationMs, staggerMs: FanStaggerMs);
        UpdateLabel(item);

        PaperVisual visual = loose.Visual;
        AnimatePose(visual, item.Stack.Position, item.Stack.Rotation, 0, MergeDurationMs, 0);
        AnimateScale(visual, 1f, 0.2f, MergeDurationMs, 0);
        AnimateOpacity(visual, 0f, MergeDurationMs, 0);
        _ = RemoveAfterAsync(visual, MergeDurationMs + 80);
    }

    private void LandLoose(LooseItem loose)
    {
        loose.Lift = 0;
        AnimatePose(loose.Visual, loose.Sheet.Position, loose.Sheet.Rotation, 0, SettleDurationMs, 0);
        AnimateShadow(loose.Visual, 0f, SettleDurationMs, animate: true);
    }

    private async Task RemoveAfterAsync(PaperVisual visual, double delayMs)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(delayMs));
        DispatcherQueue.TryEnqueue(() => _world.Children.Remove(visual.Root));
    }

    private void SetDropTarget(StackItem? target)
    {
        if (ReferenceEquals(target, _dropTarget)) return;
        if (_dropTarget is not null) AnimateRing(_dropTarget, false);
        _dropTarget = target;
        if (target is not null) AnimateRing(target, true);
    }

    private void AnimateRing(StackItem item, bool on) =>
        StartScalar(item.Ring, "Opacity", item.Ring.Opacity, on ? 1f : 0f, RingDurationMs, 0);

    private StackItem? FindStackAt(Vec2 world) =>
        SceneHitTester.HitTest(_stacks.Select(item => (SceneObject)item.Stack), world)?.Target is FolderStack stack
            ? _stacks.FirstOrDefault(item => item.Stack == stack)
            : null;

    private StackItem? StackOf(SceneObject target) =>
        target is FolderStack stack
            ? _stacks.FirstOrDefault(item => item.Stack == stack)
            : _fanOwner.TryGetValue(target.Id, out StackItem? owner) ? owner : null;

    private LooseItem? LooseOf(SceneObject target) =>
        target is Sheet sheet ? _loose.FirstOrDefault(item => item.Sheet == sheet) : null;

    // ---------------------------------------------------------------- visuals

    private PaperVisual CreateCard(Vec2 size, Color fill, Color edge, double thickness, bool folder)
    {
        var root = new Canvas { Width = size.X, Height = size.Y, IsHitTestVisible = false };
        _world.Children.Add(root);

        // Local y grows upwards on screen because the world canvas carries the projection flip.
        double strip = thickness * DeskProjection.HeightScale / DeskProjection.DepthScale;
        double shadowDrop = ShadowShiftDown / DeskProjection.DepthScale;

        Rectangle shadow = MakeRect(ShadowShiftX, -shadowDrop, size.X, size.Y, Colors.Black, radius: 8);
        root.Children.Add(shadow);
        if (strip > 0.5)
        {
            root.Children.Add(MakeRect(0, -strip, size.X, strip + 6, Darken(edge, 0.82), radius: 6));
        }

        Rectangle body = MakeRect(0, 0, size.X, size.Y, fill, radius: folder ? 10 : 5);
        body.Stroke = new SolidColorBrush(edge);
        body.StrokeThickness = 2;
        root.Children.Add(body);

        if (folder)
        {
            root.Children.Add(MakeRect(22, size.Y - 78, size.X * 0.42, 34, Lighten(fill, 0.35), radius: 6));
            root.Children.Add(MakeRect(22, 34, size.X * 0.5, 12, Darken(fill, 0.86), radius: 4));
        }
        else
        {
            double lineWidth = size.X * 0.68;
            for (int line = 0; line < 6; line++)
            {
                double width = line == 5 ? lineWidth * 0.55 : lineWidth;
                root.Children.Add(MakeRect(26, size.Y - 70 - line * 34, width, 10, PaperLine, radius: 4));
            }
        }

        var visual = new PaperVisual
        {
            Root = root,
            Comp = ElementCompositionPreview.GetElementVisual(root),
            ShadowComp = ElementCompositionPreview.GetElementVisual(shadow),
            Size = size,
        };
        visual.Comp.CenterPoint = new Vector3((float)(size.X / 2.0), (float)(size.Y / 2.0), 0f);
        visual.ShadowComp.Opacity = ShadowOpacity(0f);
        return visual;
    }

    private void InsertAbove(UIElement element, UIElement reference)
    {
        int index = _world.Children.IndexOf(reference);
        if (index < 0)
        {
            _world.Children.Add(element);
            return;
        }

        _world.Children.Remove(element);
        _world.Children.Insert(index + 1, element);
    }

    private void BringToFront(PaperVisual visual)
    {
        _world.Children.Remove(visual.Root);
        _world.Children.Add(visual.Root);
        ApplyPose(visual);
    }

    private void ApplyPose(PaperVisual visual)
    {
        visual.Comp.StopAnimation("Offset");
        visual.Comp.StopAnimation("RotationAngleInDegrees");
        visual.Comp.Offset = OffsetFor(visual);
        visual.Comp.RotationAngleInDegrees = (float)visual.Rotation;
        visual.Comp.Opacity = visual.Opacity;
        visual.Comp.Scale = new Vector3(visual.Scale, visual.Scale, 1f);
        visual.ShadowComp.Opacity = ShadowOpacity(visual.ShadowDepth);
    }

    private void RefreshStack(StackItem item, bool animate, double durationMs)
    {
        if (animate) AnimatePose(item.Card, item.Stack.Position, item.Stack.Rotation, item.Lift, durationMs, 0);
        else SetPose(item.Card, item.Stack.Position, item.Stack.Rotation, item.Lift);

        SyncFan(item, animate, durationMs, staggerMs: 0);
        UpdateLabel(item);
    }

    private void UpdateLabel(StackItem item)
    {
        item.LabelText.Text = $"{item.Stack.Count} 张";
        double screenX = item.Stack.Position.X;
        double screenY = DeskProjection.Horizon - item.Stack.Bounds.Aabb.MinY * DeskProjection.DepthScale - item.Lift;
        Canvas.SetLeft(item.LabelPill, screenX - LabelWidth / 2.0);
        Canvas.SetTop(item.LabelPill, screenY + 12.0);

        var points = new PointCollection();
        foreach (Vec2 corner in Outline(item.Stack.Bounds, item.Lift))
        {
            points.Add(new Point(corner.X, corner.Y));
        }

        item.RingShape.Points = points;
    }

    /// <summary>Projected outline of a pile, slightly inflated, in canvas coordinates.</summary>
    private static IEnumerable<Vec2> Outline(SceneRect bounds, double lift)
    {
        (double X, double Y)[] corners = [(-1.08, -1.08), (1.08, -1.08), (1.08, 1.08), (-1.08, 1.08)];
        foreach ((double x, double y) in corners)
        {
            Vec2 world = bounds.LocalPoint(x, y);
            Vec2 screen = DeskProjection.Project(new Vec3(world.X, world.Y, 0));
            yield return new Vec2(screen.X, screen.Y - lift);
        }
    }

    private void SetStackLift(StackItem item, double lift, bool animate)
    {
        item.Lift = lift;
        RefreshStack(item, animate, animate ? LiftDurationMs : 0);

        float depth = ShadowDepth(lift);
        AnimateShadow(item.Card, depth, LiftDurationMs, animate);
        foreach (FanSheet fan in item.Fans) AnimateShadow(fan.Visual, depth, LiftDurationMs, animate);
    }

    private void SetLooseLift(LooseItem item, double lift, bool animate)
    {
        item.Lift = lift;
        if (animate) AnimatePose(item.Visual, item.Sheet.Position, item.Sheet.Rotation, lift, LiftDurationMs, 0);
        else SetPose(item.Visual, item.Sheet.Position, item.Sheet.Rotation, lift);

        AnimateShadow(item.Visual, ShadowDepth(lift), LiftDurationMs, animate);
    }

    private void SetLift(SceneObject? target, double lift, bool animate)
    {
        if (target is null) return;

        StackItem? stack = StackOf(target);
        if (stack is not null)
        {
            SetStackLift(stack, lift, animate);
            return;
        }

        if (LooseOf(target) is { } loose) SetLooseLift(loose, lift, animate);
    }

    private void SetPose(PaperVisual visual, Vec2 center, double rotation, double lift)
    {
        visual.Center = center;
        visual.Rotation = rotation;
        visual.Lift = lift;
        visual.Comp.StopAnimation("Offset");
        visual.Comp.StopAnimation("RotationAngleInDegrees");
        visual.Comp.CenterPoint = new Vector3((float)(visual.Size.X / 2.0), (float)(visual.Size.Y / 2.0), 0f);
        visual.Comp.Offset = OffsetFor(visual);
        visual.Comp.RotationAngleInDegrees = (float)rotation;
    }

    private void AnimatePose(PaperVisual visual, Vec2 center, double rotation, double lift, double durationMs, double delayMs)
    {
        Vector3 from = OffsetFor(visual);
        float fromRotation = (float)visual.Rotation;
        visual.Center = center;
        visual.Rotation = rotation;
        visual.Lift = lift;

        StartVector3(visual.Comp, "Offset", from, OffsetFor(visual), durationMs, delayMs);
        StartScalar(visual.Comp, "RotationAngleInDegrees", fromRotation, (float)rotation, durationMs, delayMs);
    }

    private void SetOpacity(PaperVisual visual, float opacity)
    {
        visual.Opacity = opacity;
        visual.Comp.StopAnimation("Opacity");
        visual.Comp.Opacity = opacity;
    }

    private void AnimateOpacity(PaperVisual visual, float opacity, double durationMs, double delayMs)
    {
        float from = visual.Opacity;
        visual.Opacity = opacity;
        StartScalar(visual.Comp, "Opacity", from, opacity, durationMs, delayMs);
    }

    private void AnimateScale(PaperVisual visual, float from, float to, double durationMs, double delayMs)
    {
        visual.Scale = to;
        Vector3KeyFrameAnimation animation = Compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(0f, new Vector3(from, from, 1f));
        animation.InsertKeyFrame(1f, new Vector3(to, to, 1f), EaseOut);
        animation.Duration = TimeSpan.FromMilliseconds(durationMs);
        if (delayMs > 0) animation.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        visual.Comp.StartAnimation("Scale", animation);
    }

    private void AnimateShadow(PaperVisual visual, float depth, double durationMs, bool animate)
    {
        float from = ShadowOpacity(visual.ShadowDepth);
        visual.ShadowDepth = depth;
        float to = ShadowOpacity(depth);

        if (animate)
        {
            StartScalar(visual.ShadowComp, "Opacity", from, to, durationMs, 0);
            return;
        }

        visual.ShadowComp.StopAnimation("Opacity");
        visual.ShadowComp.Opacity = to;
    }

    private void StartScalar(Visual visual, string property, float from, float to, double durationMs, double delayMs)
    {
        ScalarKeyFrameAnimation animation = Compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0f, from);
        animation.InsertKeyFrame(1f, to, EaseOut);
        animation.Duration = TimeSpan.FromMilliseconds(durationMs);
        if (delayMs > 0) animation.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        visual.StartAnimation(property, animation);
    }

    private void StartVector3(Visual visual, string property, Vector3 from, Vector3 to, double durationMs, double delayMs)
    {
        Vector3KeyFrameAnimation animation = Compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(0f, from);
        animation.InsertKeyFrame(1f, to, EaseOut);
        animation.Duration = TimeSpan.FromMilliseconds(durationMs);
        if (delayMs > 0) animation.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        visual.StartAnimation(property, animation);
    }

    private static Vector3 OffsetFor(PaperVisual visual) => new(
        (float)(visual.Center.X - visual.Size.X / 2.0),
        (float)(visual.Center.Y - visual.Size.Y / 2.0 + visual.Lift / DeskProjection.DepthScale),
        0f);

    private static float ShadowDepth(double lift) => (float)Math.Clamp(lift / HoverLift, 0.0, 2.5);

    private static float ShadowOpacity(float depth) => 0.2f + 0.2f * depth;

    private static double SpreadOf(FolderStackState state) => state switch
    {
        FolderStackState.Closed => 0.0,
        FolderStackState.Half => 0.5,
        _ => 1.0,
    };

    private static Vec2 ClampToDesk(Vec2 center, Vec2 size)
    {
        double halfWidth = size.X / 2.0;
        double halfHeight = size.Y / 2.0;
        return new Vec2(
            Math.Clamp(center.X, SceneCanvas.SafeLeft + halfWidth, SceneCanvas.SafeRight - halfWidth),
            Math.Clamp(center.Y, DeskMinY + halfHeight, DeskMaxY - halfHeight));
    }

    private static Rectangle MakeRect(double left, double top, double width, double height, Color color, double radius = 0)
    {
        var rect = new Rectangle
        {
            Width = Math.Max(1.0, width),
            Height = Math.Max(1.0, height),
            Fill = new SolidColorBrush(color),
            RadiusX = radius,
            RadiusY = radius,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(rect, left);
        Canvas.SetTop(rect, top);
        return rect;
    }

    private static Color Darken(Color color, double factor) => Color.FromArgb(
        color.A,
        ClampByte(color.R * factor),
        ClampByte(color.G * factor),
        ClampByte(color.B * factor));

    private static Color Lighten(Color color, double amount) => Color.FromArgb(
        color.A,
        ClampByte(color.R + (255 - color.R) * amount),
        ClampByte(color.G + (255 - color.G) * amount),
        ClampByte(color.B + (255 - color.B) * amount));

    private static byte ClampByte(double value) => (byte)Math.Clamp(value, 0.0, 255.0);

    // ---------------------------------------------------------------- layout

    private void OnStageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double scale = Math.Min(e.NewSize.Width / SceneWidth, e.NewSize.Height / SceneHeight);
        if (scale <= 0) return;

        _scale.ScaleX = scale;
        _scale.ScaleY = scale;
        _translate.X = (e.NewSize.Width - SceneWidth * scale) / 2.0;
        _translate.Y = (e.NewSize.Height - SceneHeight * scale) / 2.0;
        _posesDirty = true;
    }

    private void OnWorldLayoutUpdated(object? sender, object e)
    {
        // A layout pass rewrites the composition offsets of the element visuals; restore our poses.
        if (!_posesDirty) return;
        _posesDirty = false;

        foreach (StackItem item in _stacks) RefreshStack(item, animate: false, durationMs: 0);
        foreach (LooseItem loose in _loose) ApplyPose(loose.Visual);
    }

    private Vec2 ToCanvas(Point point) => new(
        (point.X - _translate.X) / _scale.ScaleX,
        (point.Y - _translate.Y) / _scale.ScaleY);

    private static Vec2 ToWorld(Vec2 canvas)
    {
        Vec3 world = DeskProjection.UnprojectToPlane(canvas);
        return new Vec2(world.X, world.Y);
    }

    // ---------------------------------------------------------------- model

    private enum DragKind
    {
        None,
        Stack,
        Loose,
    }

    private sealed class PaperVisual
    {
        public required Canvas Root { get; init; }

        public required Visual Comp { get; init; }

        public required Visual ShadowComp { get; init; }

        public required Vec2 Size { get; init; }

        public Vec2 Center { get; set; }

        public double Rotation { get; set; }

        public double Lift { get; set; }

        public float Opacity { get; set; } = 1f;

        public float Scale { get; set; } = 1f;

        public float ShadowDepth { get; set; }
    }

    private sealed class FanSheet
    {
        public required Sheet Sheet { get; init; }

        public required PaperVisual Visual { get; init; }
    }

    private sealed class StackItem
    {
        public required FolderStack Stack { get; init; }

        public required PaperVisual Card { get; init; }

        public required Visual Ring { get; init; }

        public required Polygon RingShape { get; init; }

        public required Border LabelPill { get; init; }

        public required TextBlock LabelText { get; init; }

        public List<FanSheet> Fans { get; } = [];

        public double Lift { get; set; }
    }

    private sealed class LooseItem
    {
        public required Sheet Sheet { get; init; }

        public required PaperVisual Visual { get; init; }

        public double Lift { get; set; }
    }
}
