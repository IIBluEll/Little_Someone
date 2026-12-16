namespace LittleSomeone.Core;

public enum FURNITURE_KIND
{
    CUSHION,
    BED,
    BALL
}

public sealed record FurnitureState(Guid Id, FURNITURE_KIND Kind, WorldPoint Position, int ScalePercent, bool IsPlaced, bool IsLocked)
{
    public static FurnitureState[] CreateDefaults(WorldPoint cushion, WorldPoint bed, WorldPoint ball, Guid? cushionId = null)
    {
        return
        [
            new(cushionId ?? Guid.NewGuid(), FURNITURE_KIND.CUSHION, cushion, 100, true, false),
            new(Guid.NewGuid(), FURNITURE_KIND.BED, bed, 100, true, false),
            new(Guid.NewGuid(), FURNITURE_KIND.BALL, ball, 100, true, false)
        ];
    }
}
