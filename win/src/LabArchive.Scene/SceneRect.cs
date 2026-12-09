using System.Text.Json.Serialization;

namespace LabArchive.Scene;

/// <summary>
/// A rectangle on the desk plane, defined by its center, size and rotation around the Z axis.
/// Rotation is in degrees; positive values turn counter-clockwise on the world plane.
/// </summary>
public readonly record struct SceneRect(Vec2 Center, Vec2 Size, double Rotation = 0)
{
    [JsonIgnore]
    public double Width => Size.X;

    [JsonIgnore]
    public double Height => Size.Y;

    /// <summary>Corners in local order: left-front, right-front, right-back, left-back.</summary>
    public Vec2[] Corners() =>
    [
        LocalPoint(-1, -1),
        LocalPoint(1, -1),
        LocalPoint(1, 1),
        LocalPoint(-1, 1),
    ];

    /// <summary>Maps normalized coordinates in [-1, 1] to a world point.</summary>
    public Vec2 LocalPoint(double normalizedX, double normalizedY)
    {
        Vec2 local = new(normalizedX * Width / 2.0, normalizedY * Height / 2.0);
        return Center + local.Rotate(Rotation);
    }

    /// <summary>The left rear corner, the fan pivot of a folder stack.</summary>
    [JsonIgnore]
    public Vec2 LeftRear => LocalPoint(-1, 1);

    /// <summary>The left front corner, the fan pivot when the viewer is in front of the desk.</summary>
    [JsonIgnore]
    public Vec2 LeftFront => LocalPoint(-1, -1);

    public bool Contains(Vec2 point) => Geometry2D.Contains(Corners(), point);

    [JsonIgnore]
    public SceneBounds Aabb => SceneBounds.FromPoints(Corners());

    public static SceneRect FromCenterSize(Vec2 center, double width, double height, double rotation = 0) =>
        new(center, new Vec2(width, height), rotation);

    public override string ToString() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"center={Center} size={Size} rotation={Rotation:0.###}");
}
