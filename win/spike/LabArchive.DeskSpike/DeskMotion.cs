#nullable enable
using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace LabArchive.DeskSpike;

/// A panel that animates itself in from the hotspot it was opened from, and back out again.
internal interface IDeskPanel
{
    void Open(Point origin);

    void Close(Action completed);
}

/// Shared timings and composition helpers so every surface moves with the same hand.
internal static class DeskMotion
{
    internal const int HoverMilliseconds = 120;
    internal const int PaperMilliseconds = 200;
    internal const int DrawerMilliseconds = 180;
    internal const int FadeMilliseconds = 140;

    internal static CubicBezierEasingFunction EaseOut(Compositor compositor) =>
        compositor.CreateCubicBezierEasingFunction(new Vector2(.16f, 1f), new Vector2(.3f, 1f));

    internal static CubicBezierEasingFunction EaseIn(Compositor compositor) =>
        compositor.CreateCubicBezierEasingFunction(new Vector2(.6f, 0f), new Vector2(.8f, .2f));
    internal static void Scalar(Visual visual, string property, float from, float to, int milliseconds, CompositionEasingFunction easing)
    {
        var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(milliseconds);
        animation.InsertKeyFrame(0, from);
        animation.InsertKeyFrame(1, to, easing);
        visual.StartAnimation(property, animation);
    }

    internal static void Vector(Visual visual, string property, Vector3 from, Vector3 to, int milliseconds, CompositionEasingFunction easing)
    {
        var animation = visual.Compositor.CreateVector3KeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(milliseconds);
        animation.InsertKeyFrame(0, from);
        animation.InsertKeyFrame(1, to, easing);
        visual.StartAnimation(property, animation);
    }

    /// Runs a group of animations and reports once the whole group has settled.
    internal static void Batch(Compositor compositor, Action start, Action completed)
    {
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        start();
        batch.Completed += (_, _) => completed();
        batch.End();
    }

    internal static PathGeometry Polygon(params Point[] points)
    {
        var figure = new PathFigure { StartPoint = points[0], IsClosed = true, IsFilled = true };
        for (var index = 1; index < points.Length; index++)
            figure.Segments.Add(new LineSegment { Point = points[index] });
        return new PathGeometry { Figures = new PathFigureCollection { figure } };
    }
}
