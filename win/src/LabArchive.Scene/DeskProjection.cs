namespace LabArchive.Scene;

/// <summary>
/// The fixed 60 degree orthographic desk projection shared by both platforms.
/// </summary>
public static class DeskProjection
{
    /// <summary>Screen Y of world origin (0, 0, 0).</summary>
    public const double Horizon = 1500.0;

    /// <summary>Cosine of the 60 degree camera pitch: depth is compressed to 0.8660254.</summary>
    public const double DepthScale = 0.8660254;

    /// <summary>Sine of the camera pitch: height is compressed to 0.5.</summary>
    public const double HeightScale = 0.5;

    /// <summary>Projects a desk-space point onto the 2560 x 1600 canvas.</summary>
    public static Vec2 Project(Vec3 world) =>
        new(world.X, Horizon - world.Y * DepthScale - world.Z * HeightScale);

    /// <summary>
    /// Inverts <see cref="Project"/> for a fixed world Z. The default plane is the desk surface, z = 0.
    /// </summary>
    public static Vec3 UnprojectToPlane(Vec2 screen, double z = 0) =>
        new(screen.X, (Horizon - screen.Y - z * HeightScale) / DepthScale, z);

    /// <summary>Distance on the desk plane covered by one screen pixel of vertical movement.</summary>
    public static double ScreenPixelsToDepth(double pixels) => pixels / DepthScale;
}
