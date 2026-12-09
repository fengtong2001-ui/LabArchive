using LabArchive.Scene;

namespace LabArchive.Scene.Tests;

public class GeometryTests
{
    [Fact]
    public void Vec2_rotate_90_degrees()
    {
        Vec2 rotated = new Vec2(1, 0).Rotate(90);

        Assert.Equal(0.0, rotated.X, 6);
        Assert.Equal(1.0, rotated.Y, 6);
    }

    [Fact]
    public void Vec2_operators_and_length()
    {
        Vec2 value = new Vec2(3, 4);

        Assert.Equal(5.0, value.Length, 6);
        Assert.Equal(new Vec2(4, 6), value + new Vec2(1, 2));
        Assert.Equal(new Vec2(2, 2), value - new Vec2(1, 2));
        Assert.Equal(new Vec2(6, 8), value * 2);
        Assert.Equal(11.0, value.Dot(new Vec2(1, 2)), 6);
    }

    [Fact]
    public void Scene_rect_corners_are_centred_and_rotated()
    {
        var rect = new SceneRect(new Vec2(100, 200), new Vec2(200, 100), 30);
        Vec2[] corners = rect.Corners();

        Assert.Equal(4, corners.Length);
        Assert.Equal(100.0, corners.Average(point => point.X), 6);
        Assert.Equal(200.0, corners.Average(point => point.Y), 6);
        Assert.True(rect.Contains(rect.LocalPoint(0, 0)));
        Assert.True(rect.Contains(rect.LocalPoint(1, 0)));
    }

    [Fact]
    public void Scene_rect_left_rear_corner_is_the_fan_pivot()
    {
        var rect = new SceneRect(new Vec2(0, 0), new Vec2(400, 350), 0);

        Assert.Equal(-200.0, rect.LeftRear.X, 6);
        Assert.Equal(175.0, rect.LeftRear.Y, 6);
    }

    [Fact]
    public void Scene_bounds_contains_and_intersects()
    {
        var outer = new SceneBounds(0, 0, 100, 100);
        var inner = new SceneBounds(10, 10, 20, 20);
        var overlap = new SceneBounds(90, 90, 120, 120);
        var away = new SceneBounds(200, 200, 300, 300);

        Assert.True(outer.Contains(inner));
        Assert.True(outer.Intersects(overlap));
        Assert.False(outer.Intersects(away));
        Assert.Equal(new Vec2(50, 50), outer.Center);
    }

    [Fact]
    public void Rotated_rectangle_hit_uses_polygon_not_bounding_box()
    {
        var rect = new SceneRect(Vec2.Zero, new Vec2(200, 100), 45);

        Assert.True(rect.Contains(new Vec2(0, 0)));
        Assert.True(rect.Contains(new Vec2(60, 60)));
        Assert.False(rect.Contains(new Vec2(90, 90)));
    }

    [Fact]
    public void Rotated_rectangle_boundary_counts_as_hit()
    {
        var rect = new SceneRect(new Vec2(200, 200), new Vec2(200, 100), 30);

        Vec2 edge = rect.LocalPoint(1, 0);
        Vec2 outside = rect.Center + new Vec2(101, 0).Rotate(30);

        Assert.True(rect.Contains(edge));
        Assert.False(rect.Contains(outside));
    }

    [Fact]
    public void Polygon_intersection_detects_crossing_and_containment()
    {
        Vec2[] left = [new(0, 0), new(100, 0), new(100, 100), new(0, 100)];
        Vec2[] crossing = [new(90, 50), new(150, 50), new(150, 150), new(90, 150)];
        Vec2[] inside = [new(10, 10), new(20, 10), new(20, 20), new(10, 20)];
        Vec2[] away = [new(200, 200), new(300, 200), new(300, 300), new(200, 300)];

        Assert.True(Geometry2D.PolygonsIntersect(left, crossing));
        Assert.True(Geometry2D.PolygonsIntersect(left, inside));
        Assert.False(Geometry2D.PolygonsIntersect(left, away));
    }
}
