namespace LabArchive.Scene;

/// <summary>Small polygon helpers used by rotated rectangle hit testing.</summary>
public static class Geometry2D
{
    private const double Epsilon = 1e-7;

    /// <summary>Point in polygon test; points exactly on an edge count as inside.</summary>
    public static bool Contains(IReadOnlyList<Vec2> polygon, Vec2 point)
    {
        if (polygon.Count < 3) return false;

        bool inside = false;
        for (int index = 0, previous = polygon.Count - 1; index < polygon.Count; previous = index++)
        {
            Vec2 a = polygon[previous];
            Vec2 b = polygon[index];

            if (IsOnSegment(a, b, point)) return true;

            bool crosses = (a.Y > point.Y) != (b.Y > point.Y);
            if (crosses)
            {
                double x = (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X;
                if (point.X < x) inside = !inside;
            }
        }

        return inside;
    }

    public static double Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;

    public static bool IsOnSegment(Vec2 a, Vec2 b, Vec2 point)
    {
        Vec2 ab = b - a;
        Vec2 ap = point - a;
        if (Math.Abs(Cross(ab, ap)) > Epsilon * Math.Max(1.0, ab.Length)) return false;
        double dot = ap.Dot(ab);
        return dot >= -Epsilon && dot <= ab.LengthSquared + Epsilon;
    }

    public static bool SegmentsIntersect(Vec2 a1, Vec2 a2, Vec2 b1, Vec2 b2)
    {
        double d1 = Cross(a2 - a1, b1 - a1);
        double d2 = Cross(a2 - a1, b2 - a1);
        double d3 = Cross(b2 - b1, a1 - b1);
        double d4 = Cross(b2 - b1, a2 - b1);
        if (((d1 > Epsilon && d2 < -Epsilon) || (d1 < -Epsilon && d2 > Epsilon)) &&
            ((d3 > Epsilon && d4 < -Epsilon) || (d3 < -Epsilon && d4 > Epsilon)))
        {
            return true;
        }

        return IsOnSegment(a1, a2, b1) || IsOnSegment(a1, a2, b2) ||
               IsOnSegment(b1, b2, a1) || IsOnSegment(b1, b2, a2);
    }

    /// <summary>True when two convex or concave polygons overlap or touch.</summary>
    public static bool PolygonsIntersect(IReadOnlyList<Vec2> left, IReadOnlyList<Vec2> right)
    {
        if (left.Count < 3 || right.Count < 3) return false;

        for (int i = 0; i < left.Count; i++)
        {
            Vec2 a1 = left[i];
            Vec2 a2 = left[(i + 1) % left.Count];
            for (int j = 0; j < right.Count; j++)
            {
                if (SegmentsIntersect(a1, a2, right[j], right[(j + 1) % right.Count])) return true;
            }
        }

        return Contains(left, right[0]) || Contains(right, left[0]);
    }
}
