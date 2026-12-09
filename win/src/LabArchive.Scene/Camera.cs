namespace LabArchive.Scene;

/// <summary>Pan and zoom over the fixed orthographic projection.</summary>
public sealed class Camera
{
    public const double MinZoom = 0.25;

    public const double MaxZoom = 4.0;

    /// <summary>Screen-space translation applied after projection and zoom.</summary>
    public Vec2 Pan { get; set; } = Vec2.Zero;

    /// <summary>Uniform scale applied around the projection origin.</summary>
    public double Zoom { get; set; } = 1.0;

    /// <summary>Logical viewport size, used for centering and parallax normalization.</summary>
    public Vec2 ViewportSize { get; set; } = new(2560, 1600);

    /// <summary>Projects world space to screen space.</summary>
    public Vec2 WorldToScreen(Vec3 world) => DeskProjection.Project(world) * Zoom + Pan;

    /// <summary>Converts a screen point back to the projected plane (before unprojection).</summary>
    public Vec2 ScreenToProjected(Vec2 screen) => (screen - Pan) / Zoom;

    /// <summary>Unprojects a screen point onto the world plane at the supplied Z.</summary>
    public Vec3 Unproject(Vec2 screen, double z = 0) => DeskProjection.UnprojectToPlane(ScreenToProjected(screen), z);

    public void PanBy(Vec2 delta) => Pan += delta;

    /// <summary>Zooms while keeping <paramref name="anchor"/> fixed on screen.</summary>
    public void ZoomAt(Vec2 anchor, double factor)
    {
        Vec2 projected = ScreenToProjected(anchor);
        Zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        Pan = anchor - projected * Zoom;
    }

    /// <summary>Normalizes a screen point against the viewport center, yielding [-1, 1].</summary>
    public Vec2 NormalizedPointer(Vec2 screen)
    {
        double halfWidth = Math.Max(ViewportSize.X / 2.0, 1.0);
        double halfHeight = Math.Max(ViewportSize.Y / 2.0, 1.0);
        return new Vec2(
            Math.Clamp((screen.X - halfWidth) / halfWidth, -1.0, 1.0),
            Math.Clamp((screen.Y - halfHeight) / halfHeight, -1.0, 1.0));
    }

    /// <summary>Parallax offset for a layer at the supplied screen pointer position.</summary>
    public Vec2 ParallaxAt(SceneLayer layer, Vec2 screen)
    {
        ParallaxLayer? band = Parallax.ForLayer(layer);
        return band is null ? Vec2.Zero : Parallax.Offset(band.Value, NormalizedPointer(screen));
    }
}
