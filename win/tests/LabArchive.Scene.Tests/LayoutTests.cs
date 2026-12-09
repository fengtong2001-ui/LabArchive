using LabArchive.Scene;

namespace LabArchive.Scene.Tests;

public class LayoutTests
{
    private static readonly LayoutFolder[] Folders =
    [
        new("样品采集", 6),
        new("仪器校准", 4),
        new("缓冲液配制", 9),
    ];

    private static readonly LayoutFile[] Files =
    [
        new("样品登记", 8),
        new("温度巡检", 16),
        new("光谱扫描", 4),
        new("离心记录", 8),
        new("器材清单", 32),
    ];

    private static SceneDocument Build(DeskLayoutOptions? options = null) =>
        DeskLayout.Create(Folders, Files, options);

    [Fact]
    public void Layout_places_every_folder_and_file()
    {
        SceneDocument document = Build();

        Assert.Equal(Folders.Length + Files.Length, document.Objects.Count);
        Assert.Equal(Folders.Length, document.Objects.OfType<FolderStack>().Count());
        Assert.Equal(Files.Length, document.Objects.OfType<Sheet>().Count());
    }

    [Fact]
    public void Layout_ids_are_unique_and_stable()
    {
        SceneDocument document = Build();
        var ids = document.Objects.Select(item => item.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("folder-01", ids);
        Assert.Contains("sheet-01", ids);
    }

    [Fact]
    public void Layout_is_deterministic_for_the_same_input()
    {
        SceneDocument first = Build();
        SceneDocument second = Build();

        Assert.Equal(SceneSerializer.Serialize(first), SceneSerializer.Serialize(second));
    }

    [Fact]
    public void Layout_names_survive_as_chinese_labels()
    {
        SceneDocument document = Build();

        Assert.Contains(document.Objects, item => item.Label == "样品采集");
        Assert.Contains(document.Objects, item => item.Label == "样品登记");
    }

    [Fact]
    public void Layout_objects_do_not_overlap()
    {
        SceneDocument document = Build();

        for (int left = 0; left < document.Objects.Count; left++)
        {
            for (int right = left + 1; right < document.Objects.Count; right++)
            {
                IReadOnlyList<Vec2> a = document.Objects[left].GetHitPolygon();
                IReadOnlyList<Vec2> b = document.Objects[right].GetHitPolygon();
                Assert.False(Geometry2D.PolygonsIntersect(a, b),
                    $"{document.Objects[left].Id} overlaps {document.Objects[right].Id}");
            }
        }
    }

    [Fact]
    public void Layout_keeps_every_corner_inside_the_safe_area()
    {
        SceneDocument document = Build();
        SceneBounds safe = document.Canvas.SafeArea;

        foreach (SceneObject item in document.Objects)
        {
            foreach (Vec2 corner in item.GetHitPolygon())
            {
                Assert.True(safe.Contains(corner), $"{item.Id} corner {corner} is outside {safe}");
            }
        }
    }

    [Fact]
    public void Layout_uses_the_16_by_10_safe_area_by_default()
    {
        SceneDocument document = Build();

        Assert.Equal(SceneAspect.Wide16x10, document.Canvas.Aspect);
        Assert.Equal(new SceneBounds(150, 130, 2410, 1470), document.Canvas.SafeArea);
    }

    [Fact]
    public void Layout_supports_the_16_by_9_aspect_with_the_same_safe_area()
    {
        SceneDocument document = Build(new DeskLayoutOptions { Aspect = SceneAspect.Wide16x9 });

        Assert.Equal(SceneAspect.Wide16x9, document.Canvas.Aspect);
        Assert.Equal(new SceneBounds(150, 130, 2410, 1470), document.Canvas.SafeArea);
        Assert.True(document.Canvas.VisibleArea.Contains(document.Canvas.SafeArea));
        foreach (SceneObject item in document.Objects)
        {
            Assert.True(document.Canvas.VisibleArea.Contains(item.Bounds.Aabb));
        }
    }

    [Fact]
    public void Layout_jitter_is_small_and_bounded()
    {
        SceneDocument jittered = Build();
        SceneDocument exact = Build(new DeskLayoutOptions { MaxJitter = 0 });

        for (int index = 0; index < jittered.Objects.Count; index++)
        {
            Vec2 delta = jittered.Objects[index].Position - exact.Objects[index].Position;
            Assert.True(Math.Abs(delta.X) <= 12.0 + 1e-9, $"x jitter {delta.X} exceeded 12");
            Assert.True(Math.Abs(delta.Y) <= 12.0 + 1e-9, $"y jitter {delta.Y} exceeded 12");
        }
    }

    [Fact]
    public void Layout_assigns_increasing_z_within_each_layer()
    {
        SceneDocument document = Build();
        var sheets = document.Objects.OfType<Sheet>().ToList();

        for (int index = 1; index < sheets.Count; index++)
        {
            Assert.True(sheets[index].Z > sheets[index - 1].Z);
        }
    }

    [Fact]
    public void Layout_respects_requested_stock_thickness()
    {
        SceneDocument document = Build();
        Sheet temperature = document.Objects.OfType<Sheet>().Single(item => item.Label == "温度巡检");
        Sheet apparatus = document.Objects.OfType<Sheet>().Single(item => item.Label == "器材清单");

        Assert.Equal(16, temperature.Thickness);
        Assert.Equal(32, apparatus.Thickness);
    }

    [Fact]
    public void Layout_derives_rotation_from_name_hash()
    {
        SceneDocument first = DesktopWithSheet("实验记录 A");
        SceneDocument second = DesktopWithSheet("实验记录 A");
        SceneDocument third = DesktopWithSheet("实验记录 B");

        Assert.Equal(first.Objects[0].Rotation, second.Objects[0].Rotation, 9);
        Assert.NotEqual(first.Objects[0].Rotation, third.Objects[0].Rotation);
    }

    [Fact]
    public void Layout_handles_ten_mixed_objects_without_overlap()
    {
        var folders = Enumerable.Range(0, 4)
            .Select(index => new LayoutFolder($"文件夹 {index}", index + 2))
            .ToArray();
        int[] stock = [4, 8, 16, 32];
        var files = Enumerable.Range(0, 6)
            .Select(index => new LayoutFile($"文件 {index}", stock[index % stock.Length]))
            .ToArray();

        SceneDocument document = DeskLayout.Create(folders, files);

        Assert.Equal(10, document.Objects.Count);
        for (int left = 0; left < document.Objects.Count; left++)
        {
            for (int right = left + 1; right < document.Objects.Count; right++)
            {
                Assert.False(Geometry2D.PolygonsIntersect(
                    document.Objects[left].GetHitPolygon(),
                    document.Objects[right].GetHitPolygon()));
            }
        }
    }

    [Fact]
    public void Layout_reduces_tilt_to_fit_a_dense_desk()
    {
        var files = Enumerable.Range(0, 18)
            .Select(index => new LayoutFile($"高密度记录 {index}", 8))
            .ToArray();

        SceneDocument document = DeskLayout.Create([], files);

        Assert.Equal(18, document.Objects.Count);
        Assert.All(document.Objects, item => Assert.Equal(0.0, item.Rotation, 9));
        for (int left = 0; left < document.Objects.Count; left++)
        {
            for (int right = left + 1; right < document.Objects.Count; right++)
            {
                Assert.False(Geometry2D.PolygonsIntersect(
                    document.Objects[left].GetHitPolygon(),
                    document.Objects[right].GetHitPolygon()));
            }
        }
    }

    [Fact]
    public void Layout_throws_a_clear_error_when_objects_cannot_fit()
    {
        var tooMany = new List<LayoutFolder>();
        for (int index = 0; index < 300; index++) tooMany.Add(new LayoutFolder($"文件夹 {index}", 2));

        Assert.Throws<LayoutCapacityException>(() => DeskLayout.Create(tooMany, []));
    }

    [Fact]
    public void Layout_handles_empty_input()
    {
        SceneDocument document = DeskLayout.Create([], []);

        Assert.Empty(document.Objects);
        Assert.Equal(SceneDocument.CurrentSchemaVersion, document.SchemaVersion);
    }

    private static SceneDocument DesktopWithSheet(string name) =>
        DeskLayout.Create([], [new LayoutFile(name)]);
}
