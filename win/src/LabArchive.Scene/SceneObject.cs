using System.Text.Json.Serialization;

namespace LabArchive.Scene;

/// <summary>
/// Base type for every physical object on the desk. Position is the rotated rectangle center
/// on the world plane, Z is the small height above the desk used for draw ordering inside a layer.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(FolderStack), "folderStack")]
[JsonDerivedType(typeof(Sheet), "sheet")]
[JsonDerivedType(typeof(Drawer), "drawer")]
[JsonDerivedType(typeof(Shelf), "shelf")]
public abstract class SceneObject
{
    /// <summary>Stable document-local identifier. Hit testing returns this value.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Human readable name. Chinese names survive JSON round trips unchanged.</summary>
    public string? Label { get; set; }

    public SceneLayer Layer { get; set; }

    public Vec2 Position { get; set; }

    /// <summary>Rotation around the Z axis in degrees.</summary>
    public double Rotation { get; set; }

    /// <summary>Height above the desk. Larger values draw later inside the same layer.</summary>
    public double Z { get; set; }

    public Vec2 Size { get; set; }

    public bool Visible { get; set; } = true;

    /// <summary>The rotated rectangle used for drawing and hit testing.</summary>
    [JsonIgnore]
    public SceneRect Bounds => new(GetHitPosition(), GetHitSize(), Rotation);

    public virtual Vec2 GetHitPosition() => Position;

    public virtual Vec2 GetHitSize() => Size;

    /// <summary>Polygon used for hit testing. Defaults to the rotated rectangle corners.</summary>
    public virtual IReadOnlyList<Vec2> GetHitPolygon() => Bounds.Corners();

    /// <summary>True when <paramref name="point"/> is inside or on the edge of the hit polygon.</summary>
    public bool HitTest(Vec2 point) => Geometry2D.Contains(GetHitPolygon(), point);
}
