namespace LabArchive.Scene;

/// <summary>A folder or folder pile to place on the desk.</summary>
public sealed record LayoutFolder(string Name, int Count, string? Id = null);

/// <summary>A single file to place as a sheet. A null variant is chosen deterministically by name.</summary>
public sealed record LayoutFile(
    string Name,
    int Thickness = 8,
    SheetVariant? Variant = null,
    string? Id = null);

public sealed class DeskLayoutOptions
{
    public SceneAspect Aspect { get; init; } = SceneAspect.Wide16x10;

    /// <summary>Minimum gutter between layout cells, in world units.</summary>
    public double Gap { get; init; } = 48.0;

    public double MaxFolderRotation { get; init; } = 8.0;

    public double MaxSheetRotation { get; init; } = 14.0;

    /// <summary>Upper bound on the deterministic position jitter.</summary>
    public double MaxJitter { get; init; } = 12.0;
}

/// <summary>Raised when the requested objects cannot fit inside the safe area without overlap.</summary>
public sealed class LayoutCapacityException : InvalidOperationException
{
    public LayoutCapacityException(string message) : base(message)
    {
    }
}

/// <summary>
/// Deterministic, non-overlapping desk layout. Every rotation and jitter is derived from a stable
/// hash of the display name, so the same input always produces byte-identical geometry.
/// </summary>
public static class DeskLayout
{
    private sealed class Placement
    {
        public required SceneObject Object { get; init; }

        public required string Name { get; init; }

        public required SceneBounds Aabb { get; init; }
    }

    public static SceneDocument Create(
        IReadOnlyList<LayoutFolder> folders,
        IReadOnlyList<LayoutFile> files,
        DeskLayoutOptions? options = null)
    {
        options ??= new DeskLayoutOptions();
        var document = new SceneDocument
        {
            Canvas = new SceneCanvas { Aspect = options.Aspect },
        };

        var seeds = new List<(SceneObject Object, string Name, double Rotation)>(folders.Count + files.Count);

        for (int index = 0; index < folders.Count; index++)
        {
            LayoutFolder folder = folders[index];
            string id = folder.Id ?? $"folder-{index + 1:00}";
            double rotation = StableHash.Range(folder.Name, -options.MaxFolderRotation, options.MaxFolderRotation, salt: 1);
            FolderStackState state = folder.Count <= 0
                ? FolderStackState.Closed
                : (StableHash.Of(folder.Name) % 3) switch
                {
                    0 => FolderStackState.Closed,
                    1 => FolderStackState.Half,
                    _ => FolderStackState.Open,
                };

            var stack = new FolderStack(id, folder.Name, Vec2.Zero, folder.Count, state);
            seeds.Add((stack, folder.Name, rotation));
        }

        for (int index = 0; index < files.Count; index++)
        {
            LayoutFile file = files[index];
            string id = file.Id ?? $"sheet-{index + 1:00}";
            double rotation = StableHash.Range(file.Name, -options.MaxSheetRotation, options.MaxSheetRotation, salt: 2);
            SheetVariant variant = file.Variant ?? VariantFor(file.Name);
            int thickness = Sheet.IsAllowedThickness(file.Thickness)
                ? file.Thickness
                : Sheet.NormalizeThickness(file.Thickness <= 0 ? 8 : file.Thickness);

            var sheet = new Sheet(id, file.Name, Vec2.Zero, rotation, variant, thickness);
            seeds.Add((sheet, file.Name, rotation));
        }

        if (seeds.Count == 0) return document;

        LayoutCapacityException? lastFailure = null;
        foreach (double scale in RotationScales)
        {
            var placements = new List<Placement>(seeds.Count);
            foreach ((SceneObject item, string name, double rotation) in seeds)
            {
                item.Rotation = rotation * scale;
                placements.Add(CreatePlacement(item, name));
            }

            try
            {
                Place(placements, document.Canvas.SafeArea, options);
            }
            catch (LayoutCapacityException failure)
            {
                // Dense desks first give up part of the hash-driven tilt before giving up entirely.
                lastFailure = failure;
                continue;
            }

            for (int index = 0; index < placements.Count; index++)
            {
                SceneObject item = placements[index].Object;
                item.Z = index;
                document.Objects.Add(item);
            }

            return document;
        }

        throw lastFailure ?? new LayoutCapacityException("The requested objects cannot fit the safe area.");
    }

    private static readonly double[] RotationScales = [1.0, 0.75, 0.5, 0.25, 0.0];

    private static Placement CreatePlacement(SceneObject item, string name) =>
        new() { Object = item, Name = name, Aabb = item.Bounds.Aabb };

    private static void Place(IReadOnlyList<Placement> placements, SceneBounds safe, DeskLayoutOptions options)
    {
        double maxWidth = 0;
        double maxHeight = 0;
        foreach (Placement placement in placements)
        {
            maxWidth = Math.Max(maxWidth, placement.Aabb.Width);
            maxHeight = Math.Max(maxHeight, placement.Aabb.Height);
        }

        if (maxWidth > safe.Width || maxHeight > safe.Height)
        {
            throw new LayoutCapacityException(
                $"A single object of {maxWidth:0.#} x {maxHeight:0.#} does not fit the safe area {safe}.");
        }

        foreach (double gap in GapCandidates(options.Gap))
        {
            double cellWidth = maxWidth + gap;
            double cellHeight = maxHeight + gap;
            int columns = Math.Clamp((int)Math.Floor(safe.Width / cellWidth), 1, placements.Count);
            int rows = (placements.Count + columns - 1) / columns;
            if (rows * cellHeight > safe.Height + 1e-9) continue;

            double usedWidth = columns * cellWidth;
            double usedHeight = rows * cellHeight;
            double startX = safe.MinX + (safe.Width - usedWidth) / 2.0;
            double startY = safe.MinY + (safe.Height - usedHeight) / 2.0;

            for (int index = 0; index < placements.Count; index++)
            {
                Placement placement = placements[index];
                int column = index % columns;
                int row = index / columns;
                Vec2 cellCenter = new(
                    startX + column * cellWidth + cellWidth / 2.0,
                    startY + row * cellHeight + cellHeight / 2.0);

                double slackX = cellWidth - placement.Aabb.Width;
                double slackY = cellHeight - placement.Aabb.Height;
                double limitX = Math.Min(options.MaxJitter, slackX * 0.4);
                double limitY = Math.Min(options.MaxJitter, slackY * 0.4);
                Vec2 jitter = new(
                    (StableHash.Unit(placement.Name, salt: 11) * 2.0 - 1.0) * limitX,
                    (StableHash.Unit(placement.Name, salt: 12) * 2.0 - 1.0) * limitY);

                // The projected AABB is already accounted for, so moving the center by the jitter
                // keeps every rotated rectangle inside its own cell.
                placement.Object.Position = cellCenter + jitter;
                placement.Object.Z = index;
            }

            return;
        }

        throw new LayoutCapacityException(
            $"{placements.Count} objects cannot fit inside the safe area {safe} without overlapping.");
    }

    private static SheetVariant VariantFor(string name)
    {
        double value = StableHash.Unit(name, salt: 3);
        if (value < 0.60) return SheetVariant.Flat;
        return value < 0.85 ? SheetVariant.CurledCorner : SheetVariant.Creased;
    }

    private static IEnumerable<double> GapCandidates(double gap)
    {
        double current = Math.Max(0, gap);
        while (current > 1e-9)
        {
            yield return current;
            current /= 2.0;
        }

        yield return 0.0;
    }
}
