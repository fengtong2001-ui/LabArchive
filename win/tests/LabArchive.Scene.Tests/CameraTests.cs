using LabArchive.Scene;

namespace LabArchive.Scene.Tests;

public class CameraTests
{
    [Fact]
    public void Camera_zoom_scales_projected_coordinates()
    {
        var camera = new Camera { Zoom = 2 };

        Vec2 screen = camera.WorldToScreen(new Vec3(100, 0, 0));

        Assert.Equal(200.0, screen.X, 6);
        Assert.Equal(3000.0, screen.Y, 6);
    }

    [Fact]
    public void Camera_pan_translates_after_projection()
    {
        var camera = new Camera { Pan = new Vec2(10, -5) };

        Vec2 screen = camera.WorldToScreen(new Vec3(100, 0, 0));

        Assert.Equal(110.0, screen.X, 6);
        Assert.Equal(1495.0, screen.Y, 6);
    }

    [Fact]
    public void Zoom_at_anchor_keeps_anchor_fixed()
    {
        var camera = new Camera();
        var anchor = new Vec2(300, 400);
        Vec2 before = camera.ScreenToProjected(anchor);

        camera.ZoomAt(anchor, 2);

        Vec2 after = camera.ScreenToProjected(anchor);
        Assert.Equal(2.0, camera.Zoom, 6);
        Assert.Equal(before.X, after.X, 6);
        Assert.Equal(before.Y, after.Y, 6);
    }

    [Fact]
    public void Zoom_is_clamped_to_the_supported_range()
    {
        var camera = new Camera();

        camera.ZoomAt(Vec2.Zero, 100);
        Assert.Equal(Camera.MaxZoom, camera.Zoom, 6);

        camera.ZoomAt(Vec2.Zero, 0.0001);
        Assert.Equal(Camera.MinZoom, camera.Zoom, 6);
    }

    [Fact]
    public void Camera_unproject_returns_to_the_desk_plane()
    {
        var camera = new Camera { Pan = new Vec2(20, 30), Zoom = 1.5 };
        var world = new Vec3(400, 500, 0);

        Vec3 restored = camera.Unproject(camera.WorldToScreen(world));

        Assert.Equal(world.X, restored.X, 6);
        Assert.Equal(world.Y, restored.Y, 6);
        Assert.Equal(0.0, restored.Z, 6);
    }

    [Fact]
    public void Parallax_background_moves_opposite_the_pointer()
    {
        Vec2 offset = Parallax.Offset(ParallaxLayer.Background, new Vec2(1, 1));

        Assert.Equal(-Parallax.MaxShift, offset.X, 6);
        Assert.Equal(-Parallax.MaxShift, offset.Y, 6);
    }

    [Fact]
    public void Parallax_foreground_follows_the_pointer()
    {
        Vec2 offset = Parallax.Offset(ParallaxLayer.Foreground, new Vec2(0.5, -0.5));

        Assert.Equal(1.5, offset.X, 6);
        Assert.Equal(-1.5, offset.Y, 6);
    }

    [Fact]
    public void Parallax_midground_uses_half_strength()
    {
        Vec2 offset = Parallax.Offset(ParallaxLayer.Midground, new Vec2(1, -1));

        Assert.Equal(1.5, offset.X, 6);
        Assert.Equal(-1.5, offset.Y, 6);
    }

    [Fact]
    public void Parallax_offsets_are_bounded()
    {
        Vec2 offset = Parallax.Offset(ParallaxLayer.Foreground, new Vec2(12, -9));

        Assert.Equal(Parallax.MaxShift, offset.X, 6);
        Assert.Equal(-Parallax.MaxShift, offset.Y, 6);
    }

    [Theory]
    [InlineData(SceneLayer.BgWall, ParallaxLayer.Background)]
    [InlineData(SceneLayer.BgBench, ParallaxLayer.Background)]
    [InlineData(SceneLayer.RackWall, ParallaxLayer.Background)]
    [InlineData(SceneLayer.PropsFar, ParallaxLayer.Midground)]
    [InlineData(SceneLayer.Cabinet, ParallaxLayer.Midground)]
    [InlineData(SceneLayer.Stacks, ParallaxLayer.Midground)]
    [InlineData(SceneLayer.PropsNear, ParallaxLayer.Foreground)]
    public void Parallax_layer_mapping_matches_the_art_spec(SceneLayer layer, ParallaxLayer expected)
    {
        Assert.Equal(expected, Parallax.ForLayer(layer));
    }

    [Theory]
    [InlineData(SceneLayer.UiNative)]
    [InlineData(SceneLayer.FxLight)]
    public void Native_ui_and_light_layers_do_not_move(SceneLayer layer)
    {
        Assert.Null(Parallax.ForLayer(layer));
        Assert.Equal(Vec2.Zero, new Camera().ParallaxAt(layer, new Vec2(0, 0)));
    }

    [Fact]
    public void Camera_normalizes_pointer_against_viewport_center()
    {
        var camera = new Camera { ViewportSize = new Vec2(1000, 800) };

        Assert.Equal(new Vec2(0, 0), camera.NormalizedPointer(new Vec2(500, 400)));
        Assert.Equal(new Vec2(1, 1), camera.NormalizedPointer(new Vec2(1000, 800)));
        Assert.Equal(new Vec2(-1, -1), camera.NormalizedPointer(new Vec2(-50, -50)));
    }
}
