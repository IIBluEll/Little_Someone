using System.Buffers.Binary;

namespace LittleSomeone.Core;

public sealed class GameSimulation(GameState state, DateTimeOffset lastSimulatedAtUtc, TimeZoneInfo timeZone, IReadOnlyList<ActivityDefinition> definitions)
{
    private const double APPROACH_SPEED = 96;
    private const double WALK_DISTANCE = 150;
    private const double MIN_WALK_DISTANCE = 20;
    private static readonly TimeSpan ACTIVITY_PAUSE = TimeSpan.FromSeconds(3);
    private readonly GameClock CLOCK = new(lastSimulatedAtUtc, timeZone);
    private readonly IReadOnlyList<ActivityDefinition> DEFINITIONS = definitions;
    private readonly Random RANDOM = new();
    private DateTimeOffset _wallClockUtc = lastSimulatedAtUtc;

    public GameState State { get; private set; } = state;
    public DateTimeOffset LastSimulatedAtUtc => CLOCK.LastSimulatedAtUtc;
    public bool IsDragging { get; private set; }

    public static GameSimulation Create(DateTimeOffset utcNow, TimeZoneInfo timeZone, WorldPoint characterPosition, FurnitureState[] furniture, IReadOnlyList<ActivityDefinition> definitions)
    {
        utcNow = utcNow.ToUniversalTime();
        Guid characterId = Guid.NewGuid();
        DateOnly conditionDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, timeZone).DateTime);
        GameState initialState = new(characterId, utcNow, characterPosition, furniture, conditionDate, GetDailyCondition(characterId, conditionDate), Waiting(ACTIVITY_PAUSE), null, null);
        return new GameSimulation(initialState, utcNow, timeZone, definitions);
    }

    public void Advance(TimeSpan elapsedTime, DateTimeOffset? wallClockUtc = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsedTime, TimeSpan.Zero);
        CLOCK.Advance(elapsedTime, wallClockUtc);
        _wallClockUtc = wallClockUtc ?? LastSimulatedAtUtc;
        DateOnly date = CLOCK.GetLocalDate(_wallClockUtc);
        if (date > State.ConditionDate)
        {
            State = State with { ConditionDate = date, DailyCondition = GetDailyCondition(State.CharacterId, date) };
        }
        if (elapsedTime == TimeSpan.Zero || IsDragging)
        {
            return;
        }

        ActivityState activity = State.Activity;
        if (activity.Stage == ACTIVITY_STAGE.MOVING && activity.Kind is { } movingKind)
        {
            TimeSpan untilArrival = activity.TravelDuration - activity.TimeInStage;
            if (elapsedTime < untilArrival)
            {
                TimeSpan timeInStage = activity.TimeInStage + elapsedTime;
                double progress = (double)timeInStage.Ticks / activity.TravelDuration.Ticks;
                WorldPoint position = LifeSpace.PositionOnRoute(activity.TravelOrigin, activity.Destination, activity.Waypoints, progress);
                TimeSpan remaining = movingKind == ACTIVITY_KIND.WALK ? untilArrival - elapsedTime : activity.RemainingActivity;
                State = State with { CharacterPosition = position, Activity = activity with { TimeInStage = timeInStage, RemainingActivity = remaining } };
                return;
            }
            elapsedTime -= untilArrival;
            State = State with { CharacterPosition = activity.Destination };
            if (movingKind == ACTIVITY_KIND.WALK)
            {
                CompleteActivity(movingKind, elapsedTime);
                return;
            }
            activity = AtDestination(movingKind, activity.RemainingActivity, activity.Destination, activity.TargetFurnitureId, activity.GestureSeed);
        }
        if (activity.Stage == ACTIVITY_STAGE.ACTIVE && activity.Kind is { } activeKind)
        {
            if (elapsedTime < activity.RemainingActivity)
            {
                State = State with { Activity = activity with { RemainingActivity = activity.RemainingActivity - elapsedTime, TimeInStage = activity.TimeInStage + elapsedTime } };
                return;
            }
            CompleteActivity(activeKind, elapsedTime - activity.RemainingActivity);
            return;
        }
        State = State with { Activity = activity with { TimeInStage = activity.TimeInStage + elapsedTime } };
    }

    public void AdvanceOffline(DateTimeOffset untilUtc)
    {
        TimeSpan elapsed = untilUtc > LastSimulatedAtUtc ? untilUtc - LastSimulatedAtUtc : TimeSpan.Zero;
        Advance(elapsed, untilUtc);
    }

    public void StartActivityIfReady(LifeSpace space)
    {
        if (IsDragging || State.Activity.Stage != ACTIVITY_STAGE.WAITING || State.Activity.TimeInStage < ACTIVITY_PAUSE)
        {
            return;
        }
        List<(WorldPoint Target, WorldPoint[] Path)> walkTargets = FindWalkTargets(space);
        FurnitureSpot? cushion = FindFurnitureSpot(FURNITURE_KIND.CUSHION, space);
        FurnitureSpot? bed = FindFurnitureSpot(FURNITURE_KIND.BED, space);
        FurnitureSpot? ball = FindFurnitureSpot(FURNITURE_KIND.BALL, space);
        BehaviorContext context = new(State.DailyCondition, State.LastCompletedActivity, cushion is not null, walkTargets.Count > 0, bed is not null, ball is not null, CLOCK.IsNight(_wallClockUtc));
        ActivityCandidate? selection = BehaviorSelector.Select(BehaviorSelector.Evaluate(DEFINITIONS, context), RANDOM);
        if (selection is null)
        {
            State = State with { Activity = Waiting(TimeSpan.Zero) };
            return;
        }
        TimeSpan duration = TimeSpan.FromSeconds(selection.DurationSeconds);
        switch (selection.Definition.Kind)
        {
            case ACTIVITY_KIND.REST:
                StartAt(ACTIVITY_KIND.REST, duration, cushion);
                break;
            case ACTIVITY_KIND.WALK:
                (WorldPoint target, WorldPoint[] path) = walkTargets[RANDOM.Next(walkTargets.Count)];
                State = State with { Activity = Moving(ACTIVITY_KIND.WALK, duration, target, duration, null, path) };
                break;
            case ACTIVITY_KIND.PLAY:
                StartAt(ACTIVITY_KIND.PLAY, duration, ball);
                break;
            case ACTIVITY_KIND.SLEEP:
                StartAt(ACTIVITY_KIND.SLEEP, duration, bed ?? cushion);
                break;
        }
    }

    public ACTIVITY_GESTURE GetGesture()
    {
        if (IsDragging || State.Activity is not { Stage: ACTIVITY_STAGE.ACTIVE, Kind: ACTIVITY_KIND.REST } rest)
        {
            return ACTIVITY_GESTURE.NONE;
        }
        double seconds = rest.TimeInStage.TotalSeconds;
        double phase = seconds % 9;
        if (phase < 3.5 || phase >= 7)
        {
            return ACTIVITY_GESTURE.NONE;
        }
        uint seed = unchecked((uint)rest.GestureSeed + (uint)(seconds / 9) * 2654435761u);
        int candidateCount = State.DailyCondition is DAILY_CONDITION.DROWSY or DAILY_CONDITION.RELAXED ? 3 : 2;
        return (ACTIVITY_GESTURE)(1 + (int)(seed >> 16) % candidateCount);
    }

    public void BeginDrag()
    {
        IsDragging = true;
    }

    public void EndDrag(WorldPoint position, LifeSpace space)
    {
        IsDragging = false;
        ActivityState activity = State.Activity;
        State = State with { CharacterPosition = position };
        if (activity.Kind is { } kind && kind != ACTIVITY_KIND.WALK)
        {
            if (activity.TargetFurnitureId is null && activity.Stage == ACTIVITY_STAGE.ACTIVE)
            {
                State = State with { Activity = activity with { Destination = position } };
                return;
            }
            StartAt(kind, activity.RemainingActivity, FindActivitySpot(kind, space, activity.TargetFurnitureId), activity.GestureSeed);
        }
        else
        {
            State = State with { Activity = Waiting(ACTIVITY_PAUSE) };
        }
    }

    public void SetPlacement(WorldPoint characterPosition, FurnitureState[] furniture, LifeSpace space)
    {
        bool characterMoved = characterPosition != State.CharacterPosition;
        State = State with { CharacterPosition = characterPosition, Furniture = furniture };
        if (IsDragging || State.Activity.Kind is not { } kind)
        {
            return;
        }

        ActivityState activity = State.Activity;
        if (kind == ACTIVITY_KIND.WALK)
        {
            WorldPoint destination = space.Area.Clamp(activity.Destination);
            WorldPoint[]? path = space.FindWaypoints(characterPosition, destination, usingBed: false);
            ActivityState adjusted = path is null || destination == characterPosition ? Waiting(ACTIVITY_PAUSE) : Moving(kind, activity.RemainingActivity, destination, activity.RemainingActivity, null, path);
            State = State with { Activity = adjusted };
            return;
        }
        if (activity.TargetFurnitureId is not { } targetId)
        {
            if (characterMoved)
            {
                State = State with { Activity = activity with { Destination = characterPosition } };
            }
            return;
        }
        FurnitureSpot? spot = FindActivitySpot(kind, space, targetId);
        if (spot is null || spot.Item.Id != targetId || spot.Position != activity.Destination || characterMoved || activity.Stage == ACTIVITY_STAGE.MOVING)
        {
            StartAt(kind, activity.RemainingActivity, spot, activity.GestureSeed);
        }
    }

    public void Pet()
    {
        State = State with { LastPettedAtUtc = LastSimulatedAtUtc };
    }

    private FurnitureSpot? FindActivitySpot(ACTIVITY_KIND kind, LifeSpace space, Guid? preferredId)
    {
        if (preferredId is { } id && State.Furniture.FirstOrDefault(item => item.Id == id) is { } preferred)
        {
            FurnitureSpot? preferredSpot = FindFurnitureSpot(preferred.Kind, space);
            if (preferredSpot is not null)
            {
                return preferredSpot;
            }
        }
        return kind switch
        {
            ACTIVITY_KIND.REST => FindFurnitureSpot(FURNITURE_KIND.CUSHION, space),
            ACTIVITY_KIND.PLAY => FindFurnitureSpot(FURNITURE_KIND.BALL, space),
            ACTIVITY_KIND.SLEEP => FindFurnitureSpot(FURNITURE_KIND.BED, space) ?? FindFurnitureSpot(FURNITURE_KIND.CUSHION, space),
            _ => null
        };
    }

    private FurnitureSpot? FindFurnitureSpot(FURNITURE_KIND kind, LifeSpace space)
    {
        FurnitureState item = State.Furniture.First(furniture => furniture.Kind == kind);
        if (!item.IsPlaced || !space.Area.Contains(item.Position))
        {
            return null;
        }
        WorldPoint position = item.Position;
        if (kind == FURNITURE_KIND.BALL)
        {
            position = space.Area.Clamp(new WorldPoint(item.Position.X - 30, item.Position.Y));
        }
        WorldPoint[]? path = space.FindWaypoints(State.CharacterPosition, position, usingBed: kind == FURNITURE_KIND.BED);
        return path is null ? null : new FurnitureSpot(item, position, path);
    }

    private List<(WorldPoint Target, WorldPoint[] Path)> FindWalkTargets(LifeSpace space)
    {
        WorldPoint origin = State.CharacterPosition;
        const double diagonal = WALK_DISTANCE * 0.70710678118;
        WorldPoint[] offsets =
        [
            new(-WALK_DISTANCE, 0), new(WALK_DISTANCE, 0), new(0, -WALK_DISTANCE), new(0, WALK_DISTANCE),
            new(-diagonal, -diagonal), new(diagonal, -diagonal), new(-diagonal, diagonal), new(diagonal, diagonal)
        ];
        List<(WorldPoint Target, WorldPoint[] Path)> targets = [];
        foreach (WorldPoint offset in offsets)
        {
            WorldPoint candidate = space.Area.Clamp(new WorldPoint(origin.X + offset.X, origin.Y + offset.Y));
            double distance = origin.DistanceTo(candidate);
            if (distance < MIN_WALK_DISTANCE || space.FindWaypoints(origin, candidate, usingBed: false) is not { } path)
            {
                continue;
            }
            if (!targets.Any(target => target.Target == candidate))
            {
                targets.Add((candidate, path));
            }
        }
        return targets;
    }

    private void StartAt(ACTIVITY_KIND kind, TimeSpan remaining, FurnitureSpot? spot, int gestureSeed = 0)
    {
        WorldPoint destination = spot?.Position ?? State.CharacterPosition;
        WorldPoint[] waypoints = spot?.Waypoints ?? [];
        TimeSpan travelTime = TimeSpan.FromSeconds(LifeSpace.RouteDistance(State.CharacterPosition, destination, waypoints) / APPROACH_SPEED);
        Guid? targetId = spot?.Item.Id;
        if (kind == ACTIVITY_KIND.REST && gestureSeed == 0)
        {
            gestureSeed = RANDOM.Next(1, int.MaxValue);
        }
        if (travelTime == TimeSpan.Zero)
        {
            State = State with { CharacterPosition = destination, Activity = AtDestination(kind, remaining, destination, targetId, gestureSeed) };
            return;
        }
        State = State with { Activity = Moving(kind, remaining, destination, travelTime, targetId, waypoints) with { GestureSeed = gestureSeed } };
    }

    private void CompleteActivity(ACTIVITY_KIND kind, TimeSpan elapsedTime)
    {
        State = State with { Activity = Waiting(elapsedTime), LastCompletedActivity = kind };
    }

    private ActivityState Moving(ACTIVITY_KIND kind, TimeSpan remaining, WorldPoint destination, TimeSpan travelTime, Guid? targetId, WorldPoint[] waypoints)
    {
        return new ActivityState(ACTIVITY_STAGE.MOVING, kind, remaining, TimeSpan.Zero, State.CharacterPosition, destination, travelTime, targetId, waypoints);
    }

    private static ActivityState AtDestination(ACTIVITY_KIND kind, TimeSpan remaining, WorldPoint destination, Guid? targetId, int gestureSeed)
    {
        return new ActivityState(ACTIVITY_STAGE.ACTIVE, kind, remaining, TimeSpan.Zero, default, destination, TimeSpan.Zero, targetId, [], gestureSeed);
    }

    private static ActivityState Waiting(TimeSpan elapsedTime)
    {
        return new ActivityState(ACTIVITY_STAGE.WAITING, null, TimeSpan.Zero, elapsedTime, default, default, TimeSpan.Zero, null, []);
    }

    private static DAILY_CONDITION GetDailyCondition(Guid characterId, DateOnly date)
    {
        Span<byte> bytes = stackalloc byte[16];
        characterId.TryWriteBytes(bytes);
        uint seed = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        uint dailySeed = unchecked((uint)date.DayNumber * 2654435761u);
        return (DAILY_CONDITION)((seed ^ dailySeed) % 6);
    }

    private sealed record FurnitureSpot(FurnitureState Item, WorldPoint Position, WorldPoint[] Waypoints);
}
