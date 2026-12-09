using System.Text.Json.Serialization;

namespace LabArchive.Scene;

/// <summary>A point or direction on the desk plane or on screen. Units are logical pixels.</summary>
public readonly record struct Vec2(double X, double Y)
{
    public static readonly Vec2 Zero = new(0, 0);

    [JsonIgnore]
    public double Length => Math.Sqrt(LengthSquared);

    [JsonIgnore]
    public double LengthSquared => X * X + Y * Y;

    public static Vec2 operator +(Vec2 left, Vec2 right) => new(left.X + right.X, left.Y + right.Y);

    public static Vec2 operator -(Vec2 left, Vec2 right) => new(left.X - right.X, left.Y - right.Y);

    public static Vec2 operator -(Vec2 value) => new(-value.X, -value.Y);

    public static Vec2 operator *(Vec2 value, double scale) => new(value.X * scale, value.Y * scale);

    public static Vec2 operator *(double scale, Vec2 value) => value * scale;

    public static Vec2 operator /(Vec2 value, double divisor) => new(value.X / divisor, value.Y / divisor);

    public double Dot(Vec2 other) => X * other.X + Y * other.Y;

    /// <summary>Rotates the vector clockwise in screen space, or counter-clockwise on the world plane.</summary>
    public Vec2 Rotate(double degrees)
    {
        double radians = degrees * Math.PI / 180.0;
        double cos = Math.Cos(radians);
        double sin = Math.Sin(radians);
        return new Vec2(X * cos - Y * sin, X * sin + Y * cos);
    }

    public Vec2 Normalized()
    {
        double length = Length;
        return length <= double.Epsilon ? Zero : this / length;
    }

    public static double Distance(Vec2 left, Vec2 right) => (left - right).Length;

    public static Vec2 Lerp(Vec2 from, Vec2 to, double amount) =>
        new(from.X + (to.X - from.X) * amount, from.Y + (to.Y - from.Y) * amount);

    public override string ToString() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"({X:0.###}, {Y:0.###})");
}
