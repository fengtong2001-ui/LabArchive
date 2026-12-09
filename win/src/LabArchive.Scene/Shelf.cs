using System.Text.Json.Serialization;

namespace LabArchive.Scene;

/// <summary>One labelled slot inside a shelf group.</summary>
public sealed class ShelfBox
{
    public string Id { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    /// <summary>Folder stack currently sitting in the box, if any.</summary>
    public string? FolderId { get; set; }

    public bool Occupied { get; set; }
}

/// <summary>A named group of boxes on the wall rack.</summary>
public sealed class ShelfGroup
{
    public string Name { get; set; } = string.Empty;

    public List<ShelfBox> Boxes { get; set; } = [];
}

/// <summary>
/// The wall-mounted folder rack. It is a long row divided first into groups and then into boxes.
/// </summary>
public sealed class Shelf : SceneObject
{
    public const double DefaultWidth = 1023.0;

    public const double DefaultHeight = 91.0;

    public Shelf()
    {
        Size = new Vec2(DefaultWidth, DefaultHeight);
        Layer = SceneLayer.RackWall;
    }

    public Shelf(string id, string? label, Vec2 position)
        : this()
    {
        Id = id;
        Label = label;
        Position = position;
    }

    public List<ShelfGroup> Groups { get; set; } = [];

    [JsonIgnore]
    public int GroupCount => Groups.Count;

    [JsonIgnore]
    public int BoxCount
    {
        get
        {
            int count = 0;
            foreach (ShelfGroup group in Groups) count += group.Boxes.Count;
            return count;
        }
    }

    /// <summary>World-space bounds of one box, split evenly across the rack row.</summary>
    public SceneRect GetBoxBounds(int groupIndex, int boxIndex)
    {
        if (Groups.Count == 0) throw new InvalidOperationException("The shelf has no groups.");
        if (groupIndex < 0 || groupIndex >= Groups.Count) throw new ArgumentOutOfRangeException(nameof(groupIndex));
        ShelfGroup group = Groups[groupIndex];
        if (boxIndex < 0 || boxIndex >= group.Boxes.Count) throw new ArgumentOutOfRangeException(nameof(boxIndex));

        int boxesInGroup = Math.Max(1, group.Boxes.Count);
        double groupSpan = 2.0 / Groups.Count;
        double boxSpan = groupSpan / boxesInGroup;
        double normalizedX = -1.0 + groupIndex * groupSpan + boxIndex * boxSpan + boxSpan / 2.0;
        double boxWidth = boxSpan * Size.X / 2.0;

        var rack = new SceneRect(Position, Size, Rotation);
        return new SceneRect(rack.LocalPoint(normalizedX, 0), new Vec2(boxWidth, Size.Y), Rotation);
    }

    /// <summary>Finds the box under a world point, or null when the point misses every box.</summary>
    public ShelfBox? HitTestBox(Vec2 point)
    {
        for (int groupIndex = 0; groupIndex < Groups.Count; groupIndex++)
        {
            ShelfGroup group = Groups[groupIndex];
            for (int boxIndex = 0; boxIndex < group.Boxes.Count; boxIndex++)
            {
                if (GetBoxBounds(groupIndex, boxIndex).Contains(point)) return group.Boxes[boxIndex];
            }
        }

        return null;
    }
}
