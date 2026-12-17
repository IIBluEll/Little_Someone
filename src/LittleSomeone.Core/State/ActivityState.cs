namespace LittleSomeone.Core;

public enum ACTIVITY_STAGE
{
    WAITING = 0,
    MOVING = 1,
    ACTIVE = 2
}

public enum ACTIVITY_GESTURE
{
    NONE,
    LOOK_AROUND,
    SWING_FEET,
    DOZE
}

public sealed record ActivityState(ACTIVITY_STAGE Stage, ACTIVITY_KIND? Kind, TimeSpan RemainingActivity, TimeSpan TimeInStage, WorldPoint TravelOrigin, WorldPoint Destination, TimeSpan TravelDuration, Guid? TargetFurnitureId, WorldPoint[] Waypoints, int GestureSeed = 0, Guid? ProjectId = null, TimeSpan HobbyWork = default, bool Perching = false);
