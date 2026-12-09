namespace LabArchive.Scene;

/// <summary>
/// The eight scene layers, ordered from far to near. <see cref="FxLight"/> is an optional
/// ninth compositing layer that does not take part in parallax.
/// </summary>
public enum SceneLayer
{
    BgWall = 0,
    BgBench = 1,
    RackWall = 2,
    PropsFar = 3,
    Cabinet = 4,
    Stacks = 5,
    PropsNear = 6,
    UiNative = 7,
    FxLight = 8,
}

public static class SceneLayers
{
    /// <summary>The eight required layers, far to near.</summary>
    public static readonly IReadOnlyList<SceneLayer> Ordered =
    [
        SceneLayer.BgWall,
        SceneLayer.BgBench,
        SceneLayer.RackWall,
        SceneLayer.PropsFar,
        SceneLayer.Cabinet,
        SceneLayer.Stacks,
        SceneLayer.PropsNear,
        SceneLayer.UiNative,
    ];

    /// <summary>JSON/asset name of a layer, for example <c>bg_wall</c> or <c>props_near</c>.</summary>
    public static string Name(SceneLayer layer) => layer switch
    {
        SceneLayer.BgWall => "bg_wall",
        SceneLayer.BgBench => "bg_bench",
        SceneLayer.RackWall => "rack_wall",
        SceneLayer.PropsFar => "props_far",
        SceneLayer.Cabinet => "cabinet",
        SceneLayer.Stacks => "stacks",
        SceneLayer.PropsNear => "props_near",
        SceneLayer.UiNative => "ui_native",
        SceneLayer.FxLight => "fx_light",
        _ => throw new ArgumentOutOfRangeException(nameof(layer), layer, "Unknown scene layer."),
    };

    public static int Depth(SceneLayer layer) => (int)layer;
}
