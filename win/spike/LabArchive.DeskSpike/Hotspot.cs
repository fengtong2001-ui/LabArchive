#nullable enable
using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace LabArchive.DeskSpike;

/// <summary>
/// An invisible region over one object on the desk. Hovering lifts it: a soft edge light rises
/// 4px and the contact shadow underneath deepens. Pressing settles it 2px back down.
/// </summary>
internal sealed class Hotspot : Button
{
    private static readonly ControlTemplate SurfaceTemplate = (ControlTemplate)XamlReader.Load(
        """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
            <ContentPresenter Content="{TemplateBinding Content}" />
        </ControlTemplate>
        """);

    private readonly Grid _lift;
    private readonly Grid _shadow;
    private readonly Grid _matchEdge;
    private readonly Grid _hoverEdge;
    private bool _pointerInside;
    private bool _pressed;
    private bool _keyboardFocused;
    private float _edgeOpacity;
    private float _liftY;
    private float _shadowOpacity;
    private float _shadowY;
    private float _currentLift;
    private float _currentShadow;

    internal DeskRegion Region { get; }

    internal Hotspot(DeskRegion region)
    {
        Region = region;
        Template = SurfaceTemplate;
        Width = region.Bounds.Width;
        Height = region.Bounds.Height;
        Padding = new Thickness(0);
        UseSystemFocusVisuals = false;
        AutomationProperties.SetName(this, region.Label);

        _shadow = ContactShadow();
        _lift = new Grid();
        _lift.Children.Add(Shape(fill: DemoView.Brush(0x000000, 0)));
        _matchEdge = Edge(0xFFE7B8, 176, 22);
        _lift.Children.Add(_matchEdge);
        _hoverEdge = Edge(0xFFFFFF, 236, 20);
        _lift.Children.Add(_hoverEdge);

        var surface = new Grid();
        surface.Children.Add(_shadow);
        surface.Children.Add(_lift);
        Content = surface;

        ElementCompositionPreview.SetIsTranslationEnabled(_lift, true);
        ElementCompositionPreview.SetIsTranslationEnabled(_shadow, true);
        ProtectedCursor = Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Hand);
        ToolTipService.SetToolTip(this, region.Label);
        PointerEntered += (_, _) => { _pointerInside = true; Animate(); };
        PointerExited += (_, _) => { _pointerInside = false; _pressed = false; Animate(); };
        PointerPressed += (_, _) => { _pressed = true; Animate(); };
        PointerReleased += (_, _) => { _pressed = false; Animate(); };
        PointerCanceled += (_, _) => { _pressed = false; Animate(); };
        GotFocus += (_, _) => { _keyboardFocused = FocusState == FocusState.Keyboard; Animate(); };
        LostFocus += (_, _) => { _keyboardFocused = false; Animate(); };
    }

    internal void SetSearch(bool matches)
    {
        if (!_matchEdge.IsLoaded) return;
        var edge = ElementCompositionPreview.GetElementVisual(_matchEdge);
        DeskMotion.Scalar(edge, "Opacity", edge.Opacity, matches ? 1 : 0, DeskMotion.FadeMilliseconds,
            DeskMotion.EaseOut(edge.Compositor));
    }

    /// The darkening under a lifted object: stacked strokes widen it into a soft contact shadow.
    private Grid ContactShadow()
    {
        var shadow = new Grid { IsHitTestVisible = false };
        shadow.Children.Add(Shape(fill: DemoView.Brush(0x140E06, 20), stroke: DemoView.Brush(0x140E06, 12), thickness: 26));
        shadow.Children.Add(Shape(fill: DemoView.Brush(0x140E06, 30), stroke: DemoView.Brush(0x140E06, 20), thickness: 12));
        shadow.Children.Add(Shape(fill: DemoView.Brush(0x140E06, 40)));
        // Starts off through composition; an element opacity of 0 would hide the animation too.
        shadow.Loaded += (_, _) => ElementCompositionPreview.GetElementVisual(shadow).Opacity = 0;
        return shadow;
    }

    private Grid Edge(uint rgb, byte edgeAlpha, byte fillAlpha)
    {
        var edge = new Grid { IsHitTestVisible = false };
        edge.Children.Add(Shape(stroke: DemoView.Brush(rgb, 30), thickness: 12));
        edge.Children.Add(Shape(stroke: DemoView.Brush(rgb, 55), thickness: 6));
        edge.Children.Add(Shape(DemoView.Brush(rgb, fillAlpha), DemoView.Brush(rgb, edgeAlpha), 2));
        edge.Loaded += (_, _) => ElementCompositionPreview.GetElementVisual(edge).Opacity = 0;
        return edge;
    }

    private Path Shape(Brush? fill = null, Brush? stroke = null, double thickness = 0) =>
        new()
        {
            Data = Region.CreateGeometry(local: true),
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = thickness,
            Stretch = Stretch.None
        };

    private void Animate()
    {
        var raised = _pointerInside || _keyboardFocused;
        var lift = ElementCompositionPreview.GetElementVisual(_lift);
        var shadow = ElementCompositionPreview.GetElementVisual(_shadow);
        var easing = DeskMotion.EaseOut(lift.Compositor);
        var edgeVisual = ElementCompositionPreview.GetElementVisual(_hoverEdge);
        var duration = DeskMotion.HoverMilliseconds;

        _edgeOpacity = raised ? (_pressed ? .55f : 1f) : 0f;
        _liftY = raised ? (_pressed ? -2f : -4f) : 0f;
        _shadowOpacity = raised ? (_pressed ? .45f : 1f) : 0f;
        _shadowY = raised ? (_pressed ? 3f : 7f) : 0f;

        DeskMotion.Scalar(edgeVisual, "Opacity", edgeVisual.Opacity, _edgeOpacity, duration, easing);
        DeskMotion.Vector(lift, "Translation", new Vector3(0, _currentLift, 0), new Vector3(0, _liftY, 0), duration, easing);
        DeskMotion.Scalar(shadow, "Opacity", shadow.Opacity, _shadowOpacity, duration, easing);
        DeskMotion.Vector(shadow, "Translation", new Vector3(0, _currentShadow, 0), new Vector3(0, _shadowY, 0), duration, easing);
        _currentLift = _liftY;
        _currentShadow = _shadowY;
    }
}
