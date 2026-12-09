namespace LabArchive.Scene;

/// <summary>The three parallax bands from the art specification.</summary>
public enum ParallaxLayer
{
    Background,
    Midground,
    Foreground,
}

/// <summary>Screen-space offsets for the three parallax bands.</summary>
public static class Parallax
{
    /// <summary>Maximum offset on either axis, in logical pixels.</summary>
    public const double MaxShift = 3.0;

    /// <summary>
    /// Maps a normalized pointer position in [-1, 1] to a band offset.
    /// The background moves opposite to the pointer; the foreground follows it.
    /// </summary>
    public static Vec2 Offset(ParallaxLayer layer, Vec2 normalizedPointer, double maxShift = MaxShift)
    {
        double factor = layer switch
        {
            ParallaxLayer.Background => -1.0,
            ParallaxLayer.Midground => 0.5,
            ParallaxLayer.Foreground => 1.0,
            _ => 0.0,
        };

        double x = Math.Clamp(normalizedPointer.X, -1.0, 1.0) * factor * maxShift;
        double y = Math.Clamp(normalizedPointer.Y, -1.0, 1.0) * factor * maxShift;
        return new Vec2(x, y);
    }

    /// <summary>Returns the band for a scene layer, or null for native UI and light overlays.</summary>
    public static ParallaxLayer? ForLayer(SceneLayer layer) => layer switch
    {
        SceneLayer.BgWall or SceneLayer.BgBench or SceneLayer.RackWall => ParallaxLayer.Background,
        SceneLayer.PropsFar or SceneLayer.Cabinet or SceneLayer.Stacks => ParallaxLayer.Midground,
        SceneLayer.PropsNear => ParallaxLayer.Foreground,
        _ => null,
    };
}
