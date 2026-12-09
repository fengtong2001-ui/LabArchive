namespace LabArchive.Scene;

/// <summary>
/// A point in desk space. X runs right, Y runs into the desk depth, Z runs up toward the wall.
/// </summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static readonly Vec3 Zero = new(0, 0, 0);

    public static Vec3 operator +(Vec3 left, Vec3 right) =>
        new(left.X + right.X, left.Y + right.Y, left.Z + right.Z);

    public static Vec3 operator -(Vec3 left, Vec3 right) =>
        new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);

    public static Vec3 operator *(Vec3 value, double scale) =>
        new(value.X * scale, value.Y * scale, value.Z * scale);

    public static Vec3 operator *(double scale, Vec3 value) => value * scale;

    public override string ToString() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"({X:0.###}, {Y:0.###}, {Z:0.###})");
}
