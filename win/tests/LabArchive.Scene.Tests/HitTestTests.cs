using LabArchive.Scene;

namespace LabArchive.Scene.Tests;

public class HitTestTests
{
    private static Sheet MakeSheet(string id, Vec2 position, double rotation, double z) =>
        new(id, id, position, rotation, SheetVariant.Flat, 8) { Z = z };

    [Fact]
    public void Hit_returns_object_id_for_rotated_polygon()
    {
        var sheet = MakeSheet("sheet-a", new Vec2(100, 100), 45, 1);

        SceneHit? hit = SceneHitTester.HitTest([sheet], new Vec2(100, 100));

        Assert.NotNull(hit);
        Assert.Equal("sheet-a", hit.ObjectId);
        Assert.Same(sheet, hit.Target);
    }

    [Fact]
    public void Hit_outside_rotated_polygon_but_inside_bounding_box_returns_null()
    {
        var sheet = MakeSheet("sheet-a", new Vec2(100, 100), 45, 1);

        // (250, 250) is inside the axis-aligned bounds of the rotated sheet but outside the sheet.
        Assert.Null(SceneHitTester.HitTest([sheet], new Vec2(250, 250)));
    }

    [Fact]
    public void Hit_boundary_counts_as_a_hit()
    {
        var sheet = MakeSheet("sheet-a", new Vec2(200, 200), 30, 1);
        SceneRect bounds = sheet.Bounds;

        SceneHit? hit = SceneHitTester.HitTest([sheet], bounds.LocalPoint(1, 0));

        Assert.NotNull(hit);
        Assert.Equal("sheet-a", hit.ObjectId);
    }

    [Fact]
    public void Hit_prefers_the_nearer_layer()
    {
        var folder = new FolderStack("folder-a", "文件夹", new Vec2(100, 100), 3, FolderStackState.Closed)
        {
            Z = 50,
        };
        var sheet = MakeSheet("sheet-a", new Vec2(100, 100), 0, 1);

        SceneHit? hit = SceneHitTester.HitTest([folder, sheet], new Vec2(100, 100));

        Assert.NotNull(hit);
        Assert.Equal("sheet-a", hit.ObjectId);
        Assert.Equal(SceneLayer.PropsNear, hit.Layer);
    }

    [Fact]
    public void Hit_prefers_higher_z_inside_the_same_layer()
    {
        var low = MakeSheet("low", new Vec2(100, 100), 0, 1);
        var high = MakeSheet("high", new Vec2(100, 100), 0, 5);

        SceneHit? hit = SceneHitTester.HitTest([low, high], new Vec2(100, 100));

        Assert.NotNull(hit);
        Assert.Equal("high", hit.ObjectId);
    }

    [Fact]
    public void Hit_ignores_invisible_objects()
    {
        var invisible = MakeSheet("hidden", new Vec2(100, 100), 0, 9);
        invisible.Visible = false;

        Assert.Null(SceneHitTester.HitTest([invisible], new Vec2(100, 100)));
    }

    [Fact]
    public void Hit_all_returns_near_to_far_order()
    {
        var folder = new FolderStack("folder-a", "文件夹", new Vec2(100, 100), 3, FolderStackState.Closed)
        {
            Z = 50,
        };
        var sheet = MakeSheet("sheet-a", new Vec2(100, 100), 0, 1);

        IReadOnlyList<SceneHit> hits = SceneHitTester.HitTestAll([folder, sheet], new Vec2(100, 100));

        Assert.Equal(2, hits.Count);
        Assert.Equal("sheet-a", hits[0].ObjectId);
        Assert.Equal("folder-a", hits[1].ObjectId);
    }

    [Fact]
    public void Hit_document_uses_the_same_layer_rules()
    {
        var document = new SceneDocument();
        document.Objects.Add(new FolderStack("folder-a", "文件夹", new Vec2(0, 0), 1));
        document.Objects.Add(MakeSheet("sheet-a", new Vec2(0, 0), 0, 0));

        SceneHit? hit = SceneHitTester.HitTest(document, Vec2.Zero);

        Assert.NotNull(hit);
        Assert.Equal("sheet-a", hit.ObjectId);
    }

    [Fact]
    public void Hit_misses_empty_space()
    {
        var sheet = MakeSheet("sheet-a", new Vec2(500, 500), 0, 1);

        Assert.Null(SceneHitTester.HitTest([sheet], new Vec2(0, 0)));
    }
}
