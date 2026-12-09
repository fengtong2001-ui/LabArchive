using LabArchive.Scene;

namespace LabArchive.Scene.Tests;

public class ModelTests
{
    [Fact]
    public void Folder_fan_spans_minus_fourteen_to_plus_fourteen()
    {
        IReadOnlyList<double> angles = FolderStack.AnglesFor(5);

        Assert.Equal(5, angles.Count);
        Assert.Equal(-14.0, angles[0], 6);
        Assert.Equal(0.0, angles[2], 6);
        Assert.Equal(14.0, angles[4], 6);
    }

    [Fact]
    public void Folder_fan_angles_are_evenly_spaced()
    {
        IReadOnlyList<double> angles = FolderStack.AnglesFor(5);

        for (int index = 1; index < angles.Count; index++)
        {
            Assert.Equal(7.0, angles[index] - angles[index - 1], 6);
        }
    }

    [Fact]
    public void Folder_fan_handles_zero_and_one_sheet()
    {
        Assert.Empty(FolderStack.AnglesFor(0));
        Assert.Equal(new[] { 0.0 }, FolderStack.AnglesFor(1));
    }

    [Fact]
    public void Folder_stack_fans_at_most_five_sheets()
    {
        var stack = new FolderStack("f1", "缓冲液配方", Vec2.Zero, 40, FolderStackState.Half);

        Assert.Equal(5, stack.VisibleFanSheets);
        Assert.Equal(5, stack.FanAngles.Count);
        Assert.Equal(5, stack.FanRotations.Count);
    }

    [Fact]
    public void Folder_stack_thickness_grows_with_count_and_is_capped()
    {
        Assert.True(FolderStack.ThicknessFor(12) > FolderStack.ThicknessFor(1));
        Assert.Equal(FolderStack.MaximumThickness, FolderStack.ThicknessFor(10000), 6);
        Assert.Equal(FolderStack.BaseThickness, FolderStack.ThicknessFor(0), 6);
    }

    [Fact]
    public void Fanned_sheet_positions_rotate_around_the_left_rear_corner()
    {
        var stack = new FolderStack("f1", "样品登记", Vec2.Zero, 5, FolderStackState.Half);
        Vec2 pivot = stack.LeftRearCorner;
        double radius = Vec2.Distance(stack.Bounds.Center, pivot);

        for (int index = 0; index < stack.FanAngles.Count; index++)
        {
            Assert.Equal(radius, Vec2.Distance(stack.FanSheetPosition(index), pivot), 6);
        }
    }

    [Fact]
    public void Fan_rotation_includes_the_stack_rotation()
    {
        var stack = new FolderStack("f1", "样品登记", Vec2.Zero, 5, FolderStackState.Half)
        {
            Rotation = 8,
        };

        Assert.Equal(-6.0, stack.FanRotations[0], 6);
        Assert.Equal(22.0, stack.FanRotations[4], 6);
    }

    [Theory]
    [InlineData(DrawerState.Closed, 0.0)]
    [InlineData(DrawerState.Mid, 130.0)]
    [InlineData(DrawerState.Open, 260.0)]
    public void Drawer_states_map_to_travel(DrawerState state, double expected)
    {
        var drawer = new Drawer("d1", "抽屉", Vec2.Zero, state);

        Assert.Equal(expected, drawer.Travel, 6);
    }

    [Fact]
    public void Drawer_panel_slides_toward_the_viewer()
    {
        var drawer = new Drawer("d1", "低温样品", new Vec2(100, 200), DrawerState.Open);

        Assert.Equal(new Vec2(100, -60), drawer.PanelPosition);
        Assert.Equal(new Vec2(100, -60), drawer.Bounds.Center);
        Assert.True(drawer.HitTest(new Vec2(100, -60)));
        Assert.False(drawer.HitTest(new Vec2(100, 200)));
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(8, true)]
    [InlineData(16, true)]
    [InlineData(32, true)]
    [InlineData(12, false)]
    [InlineData(0, false)]
    public void Sheet_thickness_values_are_4_8_16_or_32(int thickness, bool allowed)
    {
        Assert.Equal(allowed, Sheet.IsAllowedThickness(thickness));
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(6, 4)]
    [InlineData(10, 8)]
    [InlineData(24, 16)]
    [InlineData(30, 32)]
    [InlineData(80, 32)]
    public void Sheet_thickness_normalizes_to_nearest_stock(int input, int expected)
    {
        Assert.Equal(expected, Sheet.NormalizeThickness(input));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(20, true)]
    [InlineData(-20, true)]
    [InlineData(20.1, false)]
    public void Sheet_rotation_is_limited_to_twenty_degrees(double rotation, bool valid)
    {
        var sheet = new Sheet { Rotation = rotation };

        Assert.Equal(valid, sheet.IsRotationValid);
    }

    [Fact]
    public void Sheet_rotation_clamp_keeps_sheets_on_the_plane()
    {
        Assert.Equal(20.0, Sheet.ClampRotation(45), 6);
        Assert.Equal(-20.0, Sheet.ClampRotation(-45), 6);
    }

    [Fact]
    public void Shelf_splits_evenly_into_groups_and_boxes()
    {
        var shelf = new Shelf("rack", "墙面资料架", new Vec2(0, 0))
        {
            Groups =
            [
                new ShelfGroup
                {
                    Name = "实验记录",
                    Boxes =
                    [
                        new ShelfBox { Id = "b1", Label = "缓冲液配方" },
                        new ShelfBox { Id = "b2", Label = "温度巡检" },
                    ],
                },
                new ShelfGroup
                {
                    Name = "样品档案",
                    Boxes =
                    [
                        new ShelfBox { Id = "b3", Label = "低温样品" },
                        new ShelfBox { Id = "b4", Label = "待检样品" },
                    ],
                },
            ],
        };

        SceneRect first = shelf.GetBoxBounds(0, 0);
        SceneRect last = shelf.GetBoxBounds(1, 1);

        Assert.Equal(255.75, first.Width, 6);
        Assert.Equal(-383.625, first.Center.X, 6);
        Assert.Equal(383.625, last.Center.X, 6);
        Assert.Equal(2, shelf.GroupCount);
        Assert.Equal(4, shelf.BoxCount);
        Assert.Equal("b4", shelf.HitTestBox(new Vec2(375, 0))?.Id);
    }

    [Fact]
    public void Scene_layer_names_match_the_asset_naming_rule()
    {
        Assert.Equal("bg_wall", SceneLayers.Name(SceneLayer.BgWall));
        Assert.Equal("props_near", SceneLayers.Name(SceneLayer.PropsNear));
        Assert.Equal("ui_native", SceneLayers.Name(SceneLayer.UiNative));
        Assert.Equal("fx_light", SceneLayers.Name(SceneLayer.FxLight));
        Assert.Equal(8, SceneLayers.Ordered.Count);
    }
}
