using System.Text.Json.Serialization;

namespace LabArchive.Scene;

public enum DrawerState
{
    Closed,
    Mid,
    Open,
}

/// <summary>A desk drawer that slides toward the viewer along the world Y axis.</summary>
public sealed class Drawer : SceneObject
{
    public const double DefaultWidth = 460.0;

    public const double DefaultHeight = 430.0;

    public const double MidTravel = 130.0;

    public const double OpenTravel = 260.0;

    public Drawer()
    {
        Size = new Vec2(DefaultWidth, DefaultHeight);
        Layer = SceneLayer.Cabinet;
    }

    public Drawer(string id, string? label, Vec2 position, DrawerState state = DrawerState.Closed)
        : this()
    {
        Id = id;
        Label = label;
        Position = position;
        State = state;
    }

    public DrawerState State { get; set; }

    /// <summary>Current travel in world units: 0 closed, 130 mid, 260 open.</summary>
    [JsonIgnore]
    public double Travel => TravelFor(State);

    /// <summary>Panel offset from the cabinet origin. Pulling out moves toward the viewer (negative Y).</summary>
    [JsonIgnore]
    public Vec2 SlideOffset => new(0, -Travel);

    [JsonIgnore]
    public Vec2 PanelPosition => Position + SlideOffset;

    public override Vec2 GetHitPosition() => PanelPosition;

    public static double TravelFor(DrawerState state) => state switch
    {
        DrawerState.Closed => 0.0,
        DrawerState.Mid => MidTravel,
        DrawerState.Open => OpenTravel,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown drawer state."),
    };

    public static DrawerState StateForTravel(double travel)
    {
        if (travel <= MidTravel / 2.0) return DrawerState.Closed;
        return travel < (MidTravel + OpenTravel) / 2.0 ? DrawerState.Mid : DrawerState.Open;
    }
}
