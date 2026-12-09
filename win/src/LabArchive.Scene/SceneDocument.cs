using System.Text.Json.Serialization;

namespace LabArchive.Scene;

public enum SceneAspect
{
    Wide16x10,
    Wide16x9,
}

/// <summary>
/// Canvas metrics. The design canvas is 2560 x 1600; 16:9 keeps the same world coordinates and
/// simply crops the top and bottom 80 pixels, so the safe area is identical for both ratios.
/// </summary>
public sealed class SceneCanvas
{
    public const double DesignWidth = 2560.0;

    public const double DesignHeight = 1600.0;

    public const double SafeLeft = 150.0;

    public const double SafeTop = 130.0;

    public const double SafeRight = 2410.0;

    public const double SafeBottom = 1470.0;

    public double Width { get; set; } = DesignWidth;

    public double Height { get; set; } = DesignHeight;

    public SceneAspect Aspect { get; set; } = SceneAspect.Wide16x10;

    public SceneBounds SafeArea { get; set; } = new(SafeLeft, SafeTop, SafeRight, SafeBottom);

    /// <summary>Area visible after the 16:9 crop, in the same 2560 x 1600 design coordinates.</summary>
    [JsonIgnore]
    public SceneBounds VisibleArea => Aspect == SceneAspect.Wide16x9
        ? new SceneBounds(0, 80, Width, 1520)
        : new SceneBounds(0, 0, Width, Height);

    public static SceneBounds DefaultSafeArea => new(SafeLeft, SafeTop, SafeRight, SafeBottom);
}

/// <summary>The serialized scene root. <see cref="SchemaVersion"/> guards forward compatibility.</summary>
public sealed class SceneDocument
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public string Name { get; set; } = "实验台面";

    public SceneCanvas Canvas { get; set; } = new();

    public List<SceneObject> Objects { get; set; } = [];
}
