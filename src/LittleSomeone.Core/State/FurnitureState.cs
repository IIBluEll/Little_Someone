namespace LittleSomeone.Core;

public enum FURNITURE_KIND
{
    CUSHION,
    BED,
    BALL,
    DRAWING_DESK,
    PLANTER
}

public sealed record FurnitureState(Guid Id, FURNITURE_KIND Kind, WorldPoint Position, int ScalePercent, bool IsPlaced, bool IsLocked)
{
    public static FurnitureState[] CreateDefaults(WorldPoint cushion, WorldPoint bed, WorldPoint ball, Guid? cushionId = null)
    {
        return
        [
            new(cushionId ?? Guid.NewGuid(), FURNITURE_KIND.CUSHION, cushion, 100, true, false),
            new(Guid.NewGuid(), FURNITURE_KIND.BED, bed, 100, true, false),
            new(Guid.NewGuid(), FURNITURE_KIND.BALL, ball, 100, true, false),
            .. CreateHobbyFurniture(cushion)
        ];
    }

    public static FurnitureState[] CreateHobbyFurniture(WorldPoint origin)
    {
        return
        [
            new(Guid.NewGuid(), FURNITURE_KIND.DRAWING_DESK, new WorldPoint(origin.X - 136, origin.Y - 115), 100, true, false),
            new(Guid.NewGuid(), FURNITURE_KIND.PLANTER, new WorldPoint(origin.X - 8, origin.Y - 120), 100, true, false)
        ];
    }
}
