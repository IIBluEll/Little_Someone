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
    private bool _summarizingOffline;
    private bool _offlineDiscoveryRecorded;

    public GameState State { get; private set; } = state;
    public DateTimeOffset LastSimulatedAtUtc => CLOCK.LastSimulatedAtUtc;
    public bool IsDragging { get; private set; }
    public bool IsHobbyWorking
    {
        get
        {
            if (IsDragging || State.Activity is not { Stage: ACTIVITY_STAGE.ACTIVE, Kind: { } kind, ProjectId: { } project } activity)
            {
                return false;
            }
            bool drawing = kind == ACTIVITY_KIND.DRAW && State.Experience.Drawings.Any(item => item.Id == project && item.CompletedAtUtc is null);
            return (drawing || kind == ACTIVITY_KIND.GARDEN) && HobbyExperience.IsWorking(kind, activity.TimeInStage);
        }
    }

    public static GameSimulation Create(DateTimeOffset utcNow, TimeZoneInfo timeZone, WorldPoint characterPosition, FurnitureState[] furniture, IReadOnlyList<ActivityDefinition> definitions)
    {
        utcNow = utcNow.ToUniversalTime();
        Guid characterId = Guid.NewGuid();
        DateOnly conditionDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, timeZone).DateTime);
        GameState initialState = new(characterId, utcNow, characterPosition, furniture, conditionDate, GetDailyCondition(characterId, conditionDate), Waiting(ACTIVITY_PAUSE), null, null, ExperienceState.EMPTY, SocialState.EMPTY);
        return new GameSimulation(initialState, utcNow, timeZone, definitions);
    }

    public void Advance(TimeSpan elapsedTime, DateTimeOffset? wallClockUtc = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsedTime, TimeSpan.Zero);
        DateTimeOffset previousUtc = LastSimulatedAtUtc;
        CLOCK.Advance(elapsedTime, wallClockUtc);
        _wallClockUtc = wallClockUtc ?? LastSimulatedAtUtc;
        DateOnly date = CLOCK.GetLocalDate(_wallClockUtc);
        if (date > State.ConditionDate)
        {
            State = State with { ConditionDate = date, DailyCondition = GetDailyCondition(State.CharacterId, date) };
        }
        ExperienceState tended = HobbyExperience.Grow(State.Experience, LastSimulatedAtUtc);
        if (tended != State.Experience)
        {
            State = State with { Experience = tended };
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
                CompleteActivity(activity, elapsedTime, EventTime(previousUtc, elapsedTime));
                return;
            }
            activity = AtDestination(movingKind, activity.RemainingActivity, activity.Destination, activity.TargetFurnitureId, activity.GestureSeed, activity.ProjectId, activity.HobbyWork);
        }
        if (activity.Stage == ACTIVITY_STAGE.ACTIVE && activity.Kind is { } activeKind)
        {
            TimeSpan spent = elapsedTime < activity.RemainingActivity ? elapsedTime : activity.RemainingActivity;
            DateTimeOffset endUtc = EventTime(previousUtc, elapsedTime - spent);
            if (activity.ProjectId is { } projectId && spent > TimeSpan.Zero)
            {
                (ExperienceState experience, TimeSpan worked) = HobbyExperience.Work(State.Experience, activeKind, projectId, activity.TimeInStage, activity.TimeInStage + spent, endUtc, State.Social.Player.FavoriteColor);
                activity = activity with { HobbyWork = activity.HobbyWork + worked };
                State = State with { Experience = experience };
            }
            if (spent < activity.RemainingActivity)
            {
                State = State with { Activity = activity with { RemainingActivity = activity.RemainingActivity - spent, TimeInStage = activity.TimeInStage + spent } };
                return;
            }
            CompleteActivity(activity, elapsedTime - spent, endUtc);
            return;
        }
        State = State with { Activity = activity with { TimeInStage = activity.TimeInStage + elapsedTime } };
    }

    public void AdvanceOffline(DateTimeOffset untilUtc, LifeSpace space)
    {
        TimeSpan gap = untilUtc - LastSimulatedAtUtc;
        if (gap <= TimeSpan.Zero)
        {
            Advance(TimeSpan.Zero, untilUtc);
            return;
        }
        _summarizingOffline = gap > TimeSpan.FromMinutes(5);
        _offlineDiscoveryRecorded = false;
        try
        {
            TimeSpan horizon = TimeSpan.FromDays(3);
            if (gap > horizon)
            {
                // Resolve the saved activity once before sampling the most recent days.
                DateTimeOffset recentStart = untilUtc - horizon;
                Advance(recentStart - LastSimulatedAtUtc, recentStart);
            }
            while (LastSimulatedAtUtc < untilUtc)
            {
                if (_summarizingOffline)
                {
                    TimeSpan slot = gap > TimeSpan.FromHours(6) ? TimeSpan.FromHours(2) : TimeSpan.FromMinutes(15);
                    SummarizeSlot(untilUtc, slot, space);
                    continue;
                }
                StartActivityIfReady(space);
                ActivityState activity = State.Activity;
                TimeSpan step = activity.Stage switch
                {
                    ACTIVITY_STAGE.MOVING => activity.TravelDuration - activity.TimeInStage,
                    ACTIVITY_STAGE.ACTIVE => activity.RemainingActivity,
                    _ => ACTIVITY_PAUSE - activity.TimeInStage
                };
                TimeSpan remaining = untilUtc - LastSimulatedAtUtc;
                if (step <= TimeSpan.Zero || step > remaining)
                {
                    step = remaining;
                }
                Advance(step, LastSimulatedAtUtc + step);
            }
        }
        finally
        {
            _summarizingOffline = false;
        }
    }

    private void SummarizeSlot(DateTimeOffset untilUtc, TimeSpan slot, LifeSpace space)
    {
        TimeSpan remaining = untilUtc - LastSimulatedAtUtc;
        DateTimeOffset end = slot < remaining ? LastSimulatedAtUtc + slot : untilUtc;
        if (State.Activity.Stage == ACTIVITY_STAGE.WAITING && State.Activity.TimeInStage < ACTIVITY_PAUSE)
        {
            TimeSpan pause = ACTIVITY_PAUSE - State.Activity.TimeInStage;
            DateTimeOffset readyAt = pause < end - LastSimulatedAtUtc ? LastSimulatedAtUtc + pause : end;
            Advance(readyAt - LastSimulatedAtUtc, readyAt);
        }
        if (LastSimulatedAtUtc < end)
        {
            StartActivityIfReady(space);
            Advance(end - LastSimulatedAtUtc, end);
        }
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
        FurnitureSpot? planter = FindFurnitureSpot(FURNITURE_KIND.PLANTER, space);
        ExperienceState experience = State.Experience;
        bool canDraw = experience.Items.Any(item => item.Kind == MATERIAL_KIND.CRAYON);
        bool canGarden = planter is not null && (experience.Plants.Length > 0 || experience.Items.Any(item => item.Kind == MATERIAL_KIND.SEED));
        bool flowerGoal = experience.FirstFlowerGoalId is { } flower && !experience.Drawings.Any(project => project.FlowerId == flower && project.CompletedAtUtc.HasValue);
        int drawingInterest = HobbyExperience.GetPreferenceBonus(experience.Drawing, State.ConditionDate);
        int gardenInterest = HobbyExperience.GetPreferenceBonus(experience.Gardening, State.ConditionDate);
        BehaviorContext context = new(State.DailyCondition, State.LastCompletedActivity, cushion is not null, walkTargets.Count > 0, bed is not null, ball is not null, CLOCK.IsNight(_wallClockUtc), canDraw, canGarden, drawingInterest, gardenInterest, flowerGoal);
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
            case ACTIVITY_KIND.DRAW:
                (ExperienceState drawing, Guid drawingId) = HobbyExperience.PrepareDrawing(experience);
                State = State with { Experience = drawing };
                StartAt(ACTIVITY_KIND.DRAW, duration, FindFurnitureSpot(FURNITURE_KIND.DRAWING_DESK, space), projectId: drawingId);
                break;
            case ACTIVITY_KIND.GARDEN:
                (ExperienceState gardening, Guid plantId) = HobbyExperience.PrepareGarden(experience);
                State = State with { Experience = gardening };
                StartAt(ACTIVITY_KIND.GARDEN, duration, planter, projectId: plantId);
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
            ContinueAt(kind, activity, FindActivitySpot(kind, space, activity.TargetFurnitureId));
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
            ContinueAt(kind, activity, spot);
        }
    }

    public void Give(MATERIAL_KIND kind)
    {
        State = State with { Experience = HobbyExperience.Give(State.Experience, kind, LastSimulatedAtUtc) };
    }

    public MemoryRecall? Recall()
    {
        (ExperienceState experience, MemoryRecall? recall) = HobbyExperience.Recall(State.Experience, GetCurrentItemId(), LastSimulatedAtUtc);
        State = State with { Experience = experience };
        return recall;
    }

    public DrawingProject? GetFlowerDrawing()
    {
        return SocialInteraction.FindFlowerDrawing(State.Experience);
    }

    public bool ShowFlowerDrawing(Guid projectId, bool reopen = false)
    {
        ExperienceState updated = SocialInteraction.Offer(State.Experience, projectId, reopen, LastSimulatedAtUtc);
        if (ReferenceEquals(updated, State.Experience))
        {
            return false;
        }
        State = State with { Experience = updated };
        return true;
    }

    public bool RespondToDrawing(Guid projectId, bool accept)
    {
        ExperienceState updated = SocialInteraction.Respond(State.Experience, projectId, accept, LastSimulatedAtUtc);
        if (ReferenceEquals(updated, State.Experience))
        {
            return false;
        }
        State = State with { Experience = updated };
        return true;
    }

    public DialogueLine? Talk()
    {
        (SocialState social, DialogueLine? line) = SocialInteraction.Talk(State, GetCurrentItemId(), LastSimulatedAtUtc);
        State = State with { Social = social };
        return line;
    }

    public void SetNames(string? characterName, string? playerAddress)
    {
        PlayerMemory player = State.Social.Player with { CharacterName = SocialInteraction.NormalizeName(characterName), PlayerAddress = SocialInteraction.NormalizeName(playerAddress) };
        State = State with { Social = State.Social with { Player = player } };
    }

    public void SetFavoriteColor(PREFERRED_COLOR? color)
    {
        if (color is { } choice && !Enum.IsDefined(choice))
        {
            throw new ArgumentOutOfRangeException(nameof(color));
        }
        State = State with { Social = State.Social with { Player = State.Social.Player with { FavoriteColor = color } } };
    }

    public DiaryEntry[] GetDiary()
    {
        return SocialInteraction.GetDiary(State.Experience, CLOCK.GetLocalDate);
    }

    public void Pet()
    {
        State = State with { LastPettedAtUtc = LastSimulatedAtUtc };
    }

    private Guid? GetCurrentItemId()
    {
        if (IsDragging || State.Activity is not { Stage: ACTIVITY_STAGE.ACTIVE, Kind: { } kind, ProjectId: { } project })
        {
            return null;
        }
        Guid? itemId = HobbyExperience.GetItemId(State.Experience, kind, project);
        return State.Experience.Items.Any(item => item.Id == itemId && item.FirstUsedAtUtc.HasValue) ? itemId : null;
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
            ACTIVITY_KIND.DRAW => FindFurnitureSpot(FURNITURE_KIND.DRAWING_DESK, space),
            ACTIVITY_KIND.GARDEN => FindFurnitureSpot(FURNITURE_KIND.PLANTER, space),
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
        if (kind is FURNITURE_KIND.BALL or FURNITURE_KIND.PLANTER)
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

    private void ContinueAt(ACTIVITY_KIND kind, ActivityState activity, FurnitureSpot? spot)
    {
        if (kind == ACTIVITY_KIND.GARDEN && spot is null && activity.ProjectId is { } project)
        {
            ExperienceState experience = HobbyExperience.FinishPractice(State.Experience, kind, project, activity.HobbyWork, State.ConditionDate);
            State = State with { Experience = experience, Activity = Waiting(ACTIVITY_PAUSE) };
            return;
        }
        StartAt(kind, activity.RemainingActivity, spot, activity.GestureSeed, activity.ProjectId, activity.HobbyWork, activity.Stage == ACTIVITY_STAGE.ACTIVE ? activity.TimeInStage : TimeSpan.Zero);
    }

    private void StartAt(ACTIVITY_KIND kind, TimeSpan remaining, FurnitureSpot? spot, int gestureSeed = 0, Guid? projectId = null, TimeSpan hobbyWork = default, TimeSpan resumedTime = default)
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
            State = State with { CharacterPosition = destination, Activity = AtDestination(kind, remaining, destination, targetId, gestureSeed, projectId, hobbyWork) with { TimeInStage = resumedTime } };
            return;
        }
        State = State with { Activity = Moving(kind, remaining, destination, travelTime, targetId, waypoints) with { GestureSeed = gestureSeed, ProjectId = projectId, HobbyWork = hobbyWork } };
    }

    private void CompleteActivity(ActivityState activity, TimeSpan elapsedTime, DateTimeOffset utcNow)
    {
        ExperienceState experience = State.Experience;
        if (activity.Kind is { } kind && activity.ProjectId is { } project)
        {
            experience = HobbyExperience.FinishPractice(experience, kind, project, activity.HobbyWork, CLOCK.GetLocalDate(utcNow));
        }
        else if (activity.Kind is ACTIVITY_KIND.WALK or ACTIVITY_KIND.PLAY)
        {
            MATERIAL_KIND first = State.CharacterId.ToByteArray()[0] % 2 == 0 ? MATERIAL_KIND.CRAYON : MATERIAL_KIND.SEED;
            int count = experience.Items.Length;
            experience = HobbyExperience.Explore(experience, first, !_summarizingOffline || !_offlineDiscoveryRecorded, utcNow);
            _offlineDiscoveryRecorded |= _summarizingOffline && experience.Items.Length > count;
        }
        State = State with { Activity = Waiting(elapsedTime), LastCompletedActivity = activity.Kind, Experience = experience };
    }

    private DateTimeOffset EventTime(DateTimeOffset start, TimeSpan timeAfterEvent)
    {
        TimeSpan advanced = LastSimulatedAtUtc - start;
        return LastSimulatedAtUtc - (timeAfterEvent < advanced ? timeAfterEvent : advanced);
    }

    private ActivityState Moving(ACTIVITY_KIND kind, TimeSpan remaining, WorldPoint destination, TimeSpan travelTime, Guid? targetId, WorldPoint[] waypoints)
    {
        return new ActivityState(ACTIVITY_STAGE.MOVING, kind, remaining, TimeSpan.Zero, State.CharacterPosition, destination, travelTime, targetId, waypoints);
    }

    private static ActivityState AtDestination(ACTIVITY_KIND kind, TimeSpan remaining, WorldPoint destination, Guid? targetId, int gestureSeed, Guid? projectId, TimeSpan hobbyWork)
    {
        return new ActivityState(ACTIVITY_STAGE.ACTIVE, kind, remaining, TimeSpan.Zero, default, destination, TimeSpan.Zero, targetId, [], gestureSeed, projectId, hobbyWork);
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
