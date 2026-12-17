namespace LittleSomeone.Core;

public enum DAILY_CONDITION
{
    ORDINARY,
    RELAXED,
    MOTIVATED,
    CURIOUS,
    DROWSY,
    SENTIMENTAL
}

public readonly record struct WorldPoint(double X, double Y)
{
    public double DistanceTo(WorldPoint other)
    {
        double dx = other.X - X;
        double dy = other.Y - Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

public readonly record struct WorldBounds(double Left, double Top, double Right, double Bottom)
{
    public bool Contains(WorldPoint point)
    {
        return point.X >= Left && point.X <= Right && point.Y >= Top && point.Y <= Bottom;
    }

    public WorldPoint Clamp(WorldPoint point)
    {
        return new WorldPoint(Math.Clamp(point.X, Left, Right), Math.Clamp(point.Y, Top, Bottom));
    }
}

public sealed record GameState(Guid CharacterId, DateTimeOffset BornAtUtc, WorldPoint CharacterPosition, FurnitureState[] Furniture, DateOnly ConditionDate, DAILY_CONDITION DailyCondition, ActivityState Activity, DateTimeOffset? LastPettedAtUtc, ACTIVITY_KIND? LastCompletedActivity, ExperienceState Experience, SocialState Social, PersonalLife? Life = null);
