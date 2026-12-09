using LabArchive.Scene;

namespace LabArchive.Scene.Tests;

public class SerializationTests
{
    private static SceneDocument CreateDocument()
    {
        var document = new SceneDocument
        {
            Name = "实验记录 2026",
            Canvas = new SceneCanvas { Aspect = SceneAspect.Wide16x9 },
        };
        document.Objects.Add(new FolderStack("f1", "缓冲液配制记录", new Vec2(100.5, 200.25), 12, FolderStackState.Half)
        {
            Rotation = -7.5,
            Z = 2,
        });
        document.Objects.Add(new Sheet("s1", "样品登记", new Vec2(300, 400), 12.5, SheetVariant.CurledCorner, 16)
        {
            CornerCurl = 0.12,
            Z = 3,
        });
        document.Objects.Add(new Drawer("d1", "低温样品", new Vec2(500, 600), DrawerState.Open)
        {
            Z = 4,
        });
        document.Objects.Add(new Shelf("rack1", "墙面资料架", new Vec2(800, 100))
        {
            Groups =
            [
                new ShelfGroup
                {
                    Name = "实验记录",
                    Boxes =
                    [
                        new ShelfBox { Id = "box-1", Label = "缓冲液配方", Occupied = true, FolderId = "f1" },
                        new ShelfBox { Id = "box-2", Label = "温度巡检" },
                    ],
                },
            ],
        });
        return document;
    }

    [Fact]
    public void Json_round_trip_preserves_object_types_and_ids()
    {
        SceneDocument original = CreateDocument();
        string json = SceneSerializer.Serialize(original);
        SceneDocument restored = SceneSerializer.Deserialize(json);

        Assert.Equal(original.Objects.Count, restored.Objects.Count);
        Assert.Equal(original.Objects.Select(item => item.Id), restored.Objects.Select(item => item.Id));
        Assert.IsType<FolderStack>(restored.Objects[0]);
        Assert.IsType<Sheet>(restored.Objects[1]);
        Assert.IsType<Drawer>(restored.Objects[2]);
        Assert.IsType<Shelf>(restored.Objects[3]);
    }

    [Fact]
    public void Json_round_trip_preserves_chinese_names()
    {
        SceneDocument restored = SceneSerializer.Deserialize(SceneSerializer.Serialize(CreateDocument()));

        Assert.Equal("实验记录 2026", restored.Name);
        Assert.Equal("缓冲液配制记录", restored.Objects[0].Label);
        Assert.Equal("样品登记", restored.Objects[1].Label);
        Assert.Equal("低温样品", restored.Objects[2].Label);
        Assert.Equal("墙面资料架", restored.Objects[3].Label);
    }

    [Fact]
    public void Json_does_not_escape_chinese_characters()
    {
        string json = SceneSerializer.Serialize(CreateDocument());

        Assert.Contains("缓冲液配制记录", json);
        Assert.DoesNotContain("\\u", json);
    }

    [Fact]
    public void Json_writes_schema_version_and_camel_case_fields()
    {
        string json = SceneSerializer.Serialize(CreateDocument());

        Assert.Contains("\"schemaVersion\": 1", json);
        Assert.Contains("\"kind\": \"folderStack\"", json);
        Assert.Contains("\"layer\": \"stacks\"", json);
        Assert.Contains("\"state\": \"half\"", json);
        Assert.Contains("\"variant\": \"curled_corner\"", json);
        Assert.Contains("\"aspect\": \"wide16x9\"", json);
    }

    [Fact]
    public void Json_round_trip_preserves_model_details()
    {
        SceneDocument restored = SceneSerializer.Deserialize(SceneSerializer.Serialize(CreateDocument()));

        var stack = Assert.IsType<FolderStack>(restored.Objects[0]);
        Assert.Equal(12, stack.Count);
        Assert.Equal(FolderStackState.Half, stack.State);
        Assert.Equal(-7.5, stack.Rotation, 6);
        Assert.Equal(new Vec2(100.5, 200.25), stack.Position);

        var sheet = Assert.IsType<Sheet>(restored.Objects[1]);
        Assert.Equal(SheetVariant.CurledCorner, sheet.Variant);
        Assert.Equal(16, sheet.Thickness);
        Assert.Equal(0.12, sheet.CornerCurl, 6);

        var drawer = Assert.IsType<Drawer>(restored.Objects[2]);
        Assert.Equal(DrawerState.Open, drawer.State);
        Assert.Equal(260.0, drawer.Travel, 6);

        var shelf = Assert.IsType<Shelf>(restored.Objects[3]);
        Assert.Equal(1, shelf.GroupCount);
        Assert.Equal(2, shelf.BoxCount);
        Assert.Equal("box-1", shelf.Groups[0].Boxes[0].Id);
        Assert.True(shelf.Groups[0].Boxes[0].Occupied);
        Assert.Equal("f1", shelf.Groups[0].Boxes[0].FolderId);
    }

    [Fact]
    public void Json_round_trip_preserves_canvas_safe_area()
    {
        SceneDocument restored = SceneSerializer.Deserialize(SceneSerializer.Serialize(CreateDocument()));

        Assert.Equal(new SceneBounds(150, 130, 2410, 1470), restored.Canvas.SafeArea);
        Assert.Equal(SceneAspect.Wide16x9, restored.Canvas.Aspect);
        Assert.Equal(new SceneBounds(0, 80, 2560, 1520), restored.Canvas.VisibleArea);
    }

    [Fact]
    public void Json_round_trip_of_layout_is_byte_identical()
    {
        SceneDocument document = DeskLayout.Create(
            [new LayoutFolder("样品采集", 5), new LayoutFolder("仪器校准", 3)],
            [new LayoutFile("样品登记", 8), new LayoutFile("温度巡检", 16)]);

        string json = SceneSerializer.Serialize(document);
        string again = SceneSerializer.Serialize(SceneSerializer.Deserialize(json));

        Assert.Equal(json, again);
    }

    [Fact]
    public void Json_rejects_a_newer_schema_version()
    {
        Assert.Throws<System.Text.Json.JsonException>(() =>
            SceneSerializer.Deserialize("{\"schemaVersion\": 999}"));
    }

    [Fact]
    public void Json_rejects_empty_input()
    {
        Assert.Throws<System.Text.Json.JsonException>(() => SceneSerializer.Deserialize("null"));
    }

    [Fact]
    public void Sample_scene_file_loads_and_uses_the_current_schema()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "samples", "scene.json");
        Assert.True(File.Exists(path), $"sample not found at {path}");

        SceneDocument document = SceneSerializer.Load(path);

        Assert.Equal(SceneDocument.CurrentSchemaVersion, document.SchemaVersion);
        Assert.NotEmpty(document.Objects);
        Assert.Contains(document.Objects, item => item is FolderStack);
        Assert.Contains(document.Objects, item => item is Sheet);
        Assert.Contains(document.Objects, item => !string.IsNullOrEmpty(item.Label) && item.Label.Any(character => character > 127));
    }

    [Fact]
    public void Save_and_load_round_trip_through_the_file_system()
    {
        string path = Path.Combine(Path.GetTempPath(), "labarchive-scene-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            SceneDocument original = CreateDocument();
            SceneSerializer.Save(path, original);
            SceneDocument restored = SceneSerializer.Load(path);

            Assert.Equal(original.Name, restored.Name);
            Assert.Equal(original.Objects.Count, restored.Objects.Count);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
