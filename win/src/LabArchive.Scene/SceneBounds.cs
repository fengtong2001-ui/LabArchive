using System.Text.Json.Serialization;

namespace LabArchive.Scene;

/// <summary>An axis-aligned rectangle in scene or screen space.</summary>
public readonly record struct SceneBounds(double MinX, double MinY, double MaxX, double MaxY)
{
    [JsonIgnore]
    public double Width => MaxX - MinX;

    [JsonIgnore]
    public double Height => MaxY - MinY;

    [JsonIgnore]
    public Vec2 Min => new(MinX, MinY);

    [JsonIgnore]
    public Vec2 Max => new(MaxX, MaxY);

    [JsonIgnore]
    public Vec2 Center => new((MinX + MaxX) / 2.0, (MinY + MaxY) / 2.0);

    public static SceneBounds FromLtrb(double left, double top, double right, double bottom) =>
        new(left, top, right, bottom);

    public static SceneBounds FromCenterSize(Vec2 center, Vec2 size) =>
        new(center.X - size.X / 2.0, center.Y - size.Y / 2.0,
            center.X + size.X / 2.0, center.Y + size.Y / 2.0);

    public static SceneBounds FromPoints(IEnumerable<Vec2> points)
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        foreach (Vec2 point in points)
        {
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
        }

        return new SceneBounds(minX, minY, maxX, maxY);
    }

    public bool Contains(Vec2 point) =>
        point.X >= MinX && point.X <= MaxX && point.Y >= MinY && point.Y <= MaxY;

    public bool Contains(SceneBounds other) =>
        other.MinX >= MinX && other.MaxX <= MaxX && other.MinY >= MinY && other.MaxY <= MaxY;

    public bool Intersects(SceneBounds other) =>
        other.MinX <= MaxX && other.MaxX >= MinX && other.MinY <= MaxY && other.MaxY >= MinY;

    public SceneBounds Expand(double amount) =>
        new(MinX - amount, MinY - amount, MaxX + amount, MaxY + amount);

    public SceneBounds Inflate(double horizontal, double vertical) =>
        new(MinX - horizontal, MinY - vertical, MaxX + horizontal, MaxY + vertical);

    public override string ToString() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[{MinX:0.###}, {MinY:0.###}] - [{MaxX:0.###}, {MaxY:0.###}]");
}
