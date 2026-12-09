using LabArchive.Scene;

namespace LabArchive.Scene.Tests;

public class ProjectionTests
{
    [Fact]
    public void Project_origin_matches_golden_value()
    {
        Vec2 screen = DeskProjection.Project(new Vec3(0, 0, 0));

        Assert.Equal(0.0, screen.X, 6);
        Assert.Equal(1500.0, screen.Y, 6);
    }

    [Fact]
    public void Project_depth_matches_golden_value()
    {
        Vec2 screen = DeskProjection.Project(new Vec3(0, 100, 0));

        Assert.Equal(0.0, screen.X, 6);
        Assert.Equal(1413.3975, screen.Y, 4);
    }

    [Fact]
    public void Project_height_matches_golden_value()
    {
        Vec2 screen = DeskProjection.Project(new Vec3(0, 0, 100));

        Assert.Equal(0.0, screen.X, 6);
        Assert.Equal(1450.0, screen.Y, 6);
    }

    [Fact]
    public void Project_keeps_world_x_unchanged()
    {
        Vec2 screen = DeskProjection.Project(new Vec3(123.25, 456.5, 78.75));

        Assert.Equal(123.25, screen.X, 6);
        Assert.Equal(1500.0 - 456.5 * 0.8660254 - 78.75 * 0.5, screen.Y, 6);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1600, 900)]
    [InlineData(-250, 1293)]
    [InlineData(2410, 130)]
    public void Unproject_and_project_round_trip_on_desk_plane(double x, double y)
    {
        var world = new Vec3(x, y, 0);
        Vec2 screen = DeskProjection.Project(world);
        Vec3 restored = DeskProjection.UnprojectToPlane(screen);

        Assert.Equal(x, restored.X, 6);
        Assert.Equal(y, restored.Y, 6);
        Assert.Equal(0.0, restored.Z, 6);
    }

    [Fact]
    public void Unproject_respects_custom_plane_height()
    {
        Vec2 screen = DeskProjection.Project(new Vec3(500, 400, 100));

        Vec3 restored = DeskProjection.UnprojectToPlane(screen, z: 100);

        Assert.Equal(500.0, restored.X, 6);
        Assert.Equal(400.0, restored.Y, 6);
        Assert.Equal(100.0, restored.Z, 6);
    }

    [Fact]
    public void Screen_pixels_convert_to_depth()
    {
        Assert.Equal(100.0 / 0.8660254, DeskProjection.ScreenPixelsToDepth(100), 6);
    }
}
