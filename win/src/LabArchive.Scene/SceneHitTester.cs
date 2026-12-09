namespace LabArchive.Scene;

/// <summary>The result of a topmost-object query. ObjectId is the value to route to the UI.</summary>
public sealed record SceneHit(string ObjectId, SceneObject Target, SceneLayer Layer, double Z);

/// <summary>Layer-aware hit testing for rotated polygons.</summary>
public static class SceneHitTester
{
    public static SceneHit? HitTest(SceneDocument document, Vec2 point) => HitTest(document.Objects, point);

    /// <summary>Returns the near-most object containing the point, or null.</summary>
    public static SceneHit? HitTest(IEnumerable<SceneObject> objects, Vec2 point)
    {
        SceneObject? best = null;
        foreach (SceneObject candidate in objects)
        {
            if (!candidate.Visible || !candidate.HitTest(point)) continue;
            if (best is null || IsAbove(candidate, best)) best = candidate;
        }

        return best is null ? null : new SceneHit(best.Id, best, best.Layer, best.Z);
    }

    /// <summary>Returns every hit sorted from nearest to farthest.</summary>
    public static IReadOnlyList<SceneHit> HitTestAll(IEnumerable<SceneObject> objects, Vec2 point)
    {
        var hits = new List<SceneHit>();
        foreach (SceneObject candidate in objects)
        {
            if (candidate.Visible && candidate.HitTest(point))
            {
                hits.Add(new SceneHit(candidate.Id, candidate, candidate.Layer, candidate.Z));
            }
        }

        hits.Sort((left, right) =>
        {
            int byLayer = ((int)right.Layer).CompareTo((int)left.Layer);
            return byLayer != 0 ? byLayer : right.Z.CompareTo(left.Z);
        });
        return hits;
    }

    /// <summary>True when <paramref name="candidate"/> draws above <paramref name="current"/>.</summary>
    public static bool IsAbove(SceneObject candidate, SceneObject current)
    {
        int candidateLayer = (int)candidate.Layer;
        int currentLayer = (int)current.Layer;
        if (candidateLayer != currentLayer) return candidateLayer > currentLayer;
        return candidate.Z >= current.Z;
    }
}
