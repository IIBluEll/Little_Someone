using System.Buffers.Binary;
using System.Text.RegularExpressions;

namespace LittleSomeone.Core;

public sealed class GameSimulation(GameState state, DateTimeOffset lastSimulatedAtUtc, TimeZoneInfo timeZone, IReadOnlyList<ActivityDefinition> definitions, LifeContent? content = null, int? seed = null)
{
    private const double APPROACH_SPEED = 96;
    private const double WALK_DISTANCE = 150;
    private const double MIN_WALK_DISTANCE = 20;
    private static readonly TimeSpan ACTIVITY_PAUSE = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan OFFLINE_DETAILED_TIME = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan OFFLINE_SUMMARY_INTERVAL = TimeSpan.FromHours(1);
    private static readonly TimeSpan OFFLINE_HORIZON = TimeSpan.FromDays(3);
    private readonly GameClock CLOCK = new(lastSimulatedAtUtc, timeZone);
    private readonly IReadOnlyList<ActivityDefinition> DEFINITIONS = definitions;
    private readonly Random RANDOM = seed.HasValue ? new Random(seed.Value) : new Random();
    private readonly LifeContent CONTENT = content ?? new LifeContent();
    private DateTimeOffset _wallClockUtc = lastSimulatedAtUtc;
    private bool _summarizingOffline;
    private bool _offlineDiscoveryRecorded;
    private DateOnly? _lastCalendarDay;

    public GameState State { get; private set; } = state with { Life = state.Life ?? PersonalLife.Create(state.CharacterId) };
    public PersonalLife Life => State.Life!;
    public bool Focused { get; set; }
    public bool EverydayTiming { get; set; }
    public ActivityCandidate[] LastCandidates { get; private set; } = [];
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

    public static GameSimulation Create(DateTimeOffset utcNow, TimeZoneInfo timeZone, WorldPoint characterPosition, FurnitureState[] furniture, IReadOnlyList<ActivityDefinition> definitions, LifeContent? content = null, int? seed = null)
    {
        utcNow = utcNow.ToUniversalTime();
        Guid characterId = Guid.NewGuid();
        if (seed.HasValue)
        {
            byte[] identity = new byte[16];
            new Random(seed.Value).NextBytes(identity);
            characterId = new Guid(identity);
        }
        DateOnly conditionDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, timeZone).DateTime);
        GameState initialState = new(characterId, utcNow, characterPosition, furniture, conditionDate, GetDailyCondition(characterId, conditionDate), Waiting(ACTIVITY_PAUSE), null, null, ExperienceState.EMPTY, SocialState.EMPTY);
        return new GameSimulation(initialState, utcNow, timeZone, definitions, content, seed);
    }

    public void Advance(TimeSpan elapsedTime, DateTimeOffset? wallClockUtc = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsedTime, TimeSpan.Zero);
        DateTimeOffset previousUtc = LastSimulatedAtUtc;
        CLOCK.Advance(elapsedTime, wallClockUtc);
        _wallClockUtc = wallClockUtc ?? LastSimulatedAtUtc;
        if (Life.MoodUntilUtc is { } moodEnd && moodEnd <= LastSimulatedAtUtc)
        {
            State = State with { Life = Life with { Mood = CHARACTER_MOOD.CALM, MoodUntilUtc = null } };
        }
        if (Life.Proposal is { } proposal && proposal.ExpiresAtUtc <= LastSimulatedAtUtc)
        {
            State = State with { Life = Life with { Proposal = null } };
        }
        DateOnly date = CLOCK.GetLocalDate(_wallClockUtc);
        if (date > State.ConditionDate)
        {
            State = State with { ConditionDate = date, DailyCondition = GetDailyCondition(State.CharacterId, date) };
        }
        if (date >= State.ConditionDate && date != _lastCalendarDay)
        {
            UpdateCalendar(date);
            _lastCalendarDay = date;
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
            activity = AtDestination(movingKind, activity.RemainingActivity, activity.Destination, activity.TargetFurnitureId, activity.GestureSeed, activity.ProjectId, activity.HobbyWork) with { Perching = activity.Perching };
        }
        if (activity.Stage == ACTIVITY_STAGE.ACTIVE && activity.Kind is { } activeKind)
        {
            TimeSpan spent = elapsedTime < activity.RemainingActivity ? elapsedTime : activity.RemainingActivity;
            DateTimeOffset endUtc = EventTime(previousUtc, elapsedTime - spent);
            if (activity.ProjectId is { } projectId && spent > TimeSpan.Zero)
            {
                if (PersonalLife.ToolFor(activeKind).HasValue)
                {
                    AdvanceExtraHobby(activeKind, projectId, spent, endUtc);
                }
                else
                {
                    (ExperienceState experience, TimeSpan worked) = HobbyExperience.Work(State.Experience, activeKind, projectId, activity.TimeInStage, activity.TimeInStage + spent, endUtc, State.Social.Player.FavoriteColor);
                    activity = activity with { HobbyWork = activity.HobbyWork + worked };
                    State = State with { Experience = experience };
                }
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
        _summarizingOffline = gap > OFFLINE_HORIZON;
        _offlineDiscoveryRecorded = false;
        try
        {
            int itemsAtStart = State.Experience.Items.Length;
            if (gap > OFFLINE_HORIZON)
            {
                // Resolve the saved activity once before sampling the most recent days.
                DateTimeOffset recentStart = untilUtc - OFFLINE_HORIZON;
                Advance(recentStart - LastSimulatedAtUtc, recentStart);
            }
            DateTimeOffset detailedEnd = untilUtc - LastSimulatedAtUtc > OFFLINE_DETAILED_TIME ? LastSimulatedAtUtc + OFFLINE_DETAILED_TIME : untilUtc;
            AdvanceOfflineActivities(detailedEnd, space);
            _summarizingOffline = true;
            _offlineDiscoveryRecorded |= State.Experience.Items.Length > itemsAtStart;
            while (LastSimulatedAtUtc < untilUtc)
            {
                SummarizeSlot(untilUtc, space);
            }
        }
        finally
        {
            _summarizingOffline = false;
        }
    }

    private void AdvanceOfflineActivities(DateTimeOffset untilUtc, LifeSpace space)
    {
        while (LastSimulatedAtUtc < untilUtc)
        {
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

    private void SummarizeSlot(DateTimeOffset untilUtc, LifeSpace space)
    {
        TimeSpan remaining = untilUtc - LastSimulatedAtUtc;
        DateTimeOffset end = OFFLINE_SUMMARY_INTERVAL < remaining ? LastSimulatedAtUtc + OFFLINE_SUMMARY_INTERVAL : untilUtc;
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
        BehaviorContext context = new(State.DailyCondition, State.LastCompletedActivity, cushion is not null, walkTargets.Count > 0, bed is not null, ball is not null, CLOCK.IsNight(_wallClockUtc), canDraw, canGarden, drawingInterest, gardenInterest, flowerGoal, experience.Items.Select(item => item.Kind).ToHashSet(), Life, Focused, GetFact, EverydayTiming);
        LastCandidates = BehaviorSelector.Evaluate(DEFINITIONS, context, CONTENT);
        ActivityCandidate? selection = BehaviorSelector.Select(LastCandidates, RANDOM);
        if (selection is null)
        {
            State = State with { Activity = Waiting(TimeSpan.Zero) };
            return;
        }
        TimeSpan duration = TimeSpan.FromSeconds(selection.DurationSeconds);
        if (Life.Proposal?.Activity == selection.Definition.Kind)
        {
            State = State with { Life = Life with { Proposal = null } };
        }
        switch (selection.Definition.Kind)
        {
            case ACTIVITY_KIND.REST:
                if (space.Perch is { } perch && (cushion is null || RANDOM.Next(4) == 0) && space.FindWaypoints(State.CharacterPosition, perch, usingBed: false) is { } perchRoute && perch.DistanceTo(State.CharacterPosition) > 1)
                {
                    TimeSpan approach = TimeSpan.FromSeconds(LifeSpace.RouteDistance(State.CharacterPosition, perch, perchRoute) / APPROACH_SPEED);
                    State = State with { Activity = Moving(ACTIVITY_KIND.REST, duration, perch, approach, null, perchRoute) with { Perching = true, GestureSeed = RANDOM.Next(1, int.MaxValue) } };
                }
                else
                {
                    StartAt(ACTIVITY_KIND.REST, duration, cushion);
                }
                break;
            case ACTIVITY_KIND.WALK:
                (WorldPoint target, WorldPoint[] path) = walkTargets[RANDOM.Next(walkTargets.Count)];
                State = State with { Activity = Moving(ACTIVITY_KIND.WALK, duration, target, duration, null, path) };
                break;
            case ACTIVITY_KIND.PLAY:
                StartAt(ACTIVITY_KIND.PLAY, duration, ball);
                break;
            case ACTIVITY_KIND.SLEEP:
                FurnitureSpot? preferredSleepSpot = Life.SleepHabit is { Days: >= 2 } habit && cushion?.Item.Id == habit.FurnitureId ? cushion : bed ?? cushion;
                StartAt(ACTIVITY_KIND.SLEEP, duration, preferredSleepSpot);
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
            case ACTIVITY_KIND.READ:
            case ACTIVITY_KIND.MUSIC:
            case ACTIVITY_KIND.GAME:
            case ACTIVITY_KIND.CRAFT:
                ACTIVITY_KIND kind = selection.Definition.Kind;
                OwnedMaterial material = experience.Items.First(item => item.Kind == PersonalLife.ToolFor(kind));
                StartAt(kind, duration, kind == ACTIVITY_KIND.CRAFT ? FindFurnitureSpot(FURNITURE_KIND.DRAWING_DESK, space) : cushion, projectId: material.Id);
                break;
        }
    }

    public ACTIVITY_GESTURE GetGesture()
    {
        if (IsDragging || State.Activity is not { Stage: ACTIVITY_STAGE.ACTIVE, Kind: { } kind } rest)
        {
            return ACTIVITY_GESTURE.NONE;
        }
        double seconds = rest.TimeInStage.TotalSeconds;
        GestureDefinition[] gestures = CONTENT.Gestures.Where(item => item.Activity == kind && (item.When?.Matches(GetFact) ?? true)).ToArray();
        if (gestures.Length > 0)
        {
            int slotSeconds = Math.Max(12, gestures.Max(item => item.Seconds) + 2);
            int roll = (int)(unchecked((uint)rest.GestureSeed + (uint)(seconds / slotSeconds) * 2654435761u) % (uint)gestures.Sum(item => item.Weight));
            foreach (GestureDefinition gesture in gestures)
            {
                roll -= gesture.Weight;
                if (roll < 0)
                {
                    return seconds % slotSeconds < gesture.Seconds ? gesture.Gesture : ACTIVITY_GESTURE.NONE;
                }
            }
        }
        if (kind != ACTIVITY_KIND.REST)
        {
            return ACTIVITY_GESTURE.NONE;
        }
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
        State = State with { CharacterPosition = space.FindAllowedPoint(position) ?? State.CharacterPosition };
        position = State.CharacterPosition;
        if (activity.Perching)
        {
            ContinueAt(ACTIVITY_KIND.REST, activity, FindFurnitureSpot(FURNITURE_KIND.CUSHION, space));
            return;
        }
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
        characterPosition = space.FindAllowedPoint(characterPosition) ?? State.CharacterPosition;
        bool characterMoved = characterPosition != State.CharacterPosition;
        State = State with { CharacterPosition = characterPosition, Furniture = furniture };
        if (IsDragging || State.Activity.Kind is not { } kind)
        {
            return;
        }

        ActivityState activity = State.Activity;
        if (activity.Perching)
        {
            if (space.Perch != activity.Destination || characterMoved)
            {
                ContinueAt(ACTIVITY_KIND.REST, activity, FindFurnitureSpot(FURNITURE_KIND.CUSHION, space));
            }
            return;
        }
        if (kind == ACTIVITY_KIND.WALK)
        {
            WorldPoint destination = space.FindAllowedPoint(activity.Destination) ?? characterPosition;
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
        State = State with { Experience = HobbyExperience.Give(State.Experience, kind, LastSimulatedAtUtc), Life = Life with { Mood = CHARACTER_MOOD.PLEASED, MoodUntilUtc = LastSimulatedAtUtc.AddMinutes(2) } };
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
        if (CONTENT.Interactions.Any(interaction => interaction.Trigger == "talk"))
        {
            return Interact("talk");
        }
        (SocialState social, DialogueLine? line) = SocialInteraction.Talk(State, GetCurrentItemId(), LastSimulatedAtUtc);
        State = State with { Social = social };
        return line;
    }

    public DialogueLine? Interact(string trigger, bool autonomous = false)
    {
        if (autonomous && Focused)
        {
            return null;
        }
        InteractionDefinition? interaction = CONTENT.Interactions.FirstOrDefault(item => item.Trigger == trigger && item.Autonomous == autonomous && (item.When?.Matches(GetFact) ?? true));
        if (interaction is null)
        {
            return null;
        }
        DialogueDefinition[] lines = CONTENT.GetDialogueCandidates(interaction.DialogueGroup, GetFact)
            .Where(line => !State.Social.ShownLines.Any(use => use.LineId == line.Id && LastSimulatedAtUtc - use.ShownAtUtc < TimeSpan.FromSeconds(line.RepeatSeconds))).ToArray();
        if (lines.Length == 0)
        {
            return null;
        }
        if (autonomous && RANDOM.Next(100) >= (Life.Temperament.Sociability * 2 + Life.Learned.Sociability * 3) / 5)
        {
            return null;
        }
        int roll = RANDOM.Next(lines.Sum(line => line.Weight));
        foreach (DialogueDefinition line in lines)
        {
            roll -= line.Weight;
            if (roll >= 0)
            {
                continue;
            }
            DialogueUse[] shown = [.. State.Social.ShownLines.Where(use => use.LineId != line.Id), new DialogueUse(line.Id, LastSimulatedAtUtc)];
            State = State with { Social = State.Social with { ShownLines = shown } };
            string address = State.Social.Player.PlayerAddress is { } player ? player + ", " : "";
            string text = Regex.Replace(line.Text, @"\{(?:player|character)\}", match => match.Value == "{player}" ? address : State.Social.Player.CharacterName ?? "아이");
            return new DialogueLine(line.Id, text, line.AsksForColor);
        }
        return null;
    }

    public bool GetFact(LIFE_FACT fact) => fact switch
    {
        LIFE_FACT.FIRST_GIFT_IN_USE => GetCurrentItemId() is { } current && State.Experience.Memories.Any(memory => memory.Kind == MEMORY_KIND.FIRST_GIFT && memory.ItemId == current),
        LIFE_FACT.FIRST_CRAYON_IN_USE => State.Activity.Kind == ACTIVITY_KIND.DRAW && GetFact(LIFE_FACT.FIRST_GIFT_IN_USE),
        LIFE_FACT.COLOR_UNKNOWN => State.Social.Player.FavoriteColor is null,
        LIFE_FACT.FLOWER_OFFERED => GetFlowerDrawing() is { OfferedAtUtc: not null, DeferredAtUtc: null, ReceivedAtUtc: null },
        LIFE_FACT.GARDENING => State.Activity is { Stage: ACTIVITY_STAGE.ACTIVE, Kind: ACTIVITY_KIND.GARDEN },
        LIFE_FACT.FOCUSED => Focused,
        LIFE_FACT.NIGHT => CLOCK.IsNight(_wallClockUtc),
        LIFE_FACT.HAS_CUSHION => State.Furniture.Any(item => item.Kind == FURNITURE_KIND.CUSHION && item.IsPlaced),
        LIFE_FACT.SPRING => State.ConditionDate.Month is >= 3 and <= 5,
        LIFE_FACT.SUMMER => State.ConditionDate.Month is >= 6 and <= 8,
        LIFE_FACT.AUTUMN => State.ConditionDate.Month is >= 9 and <= 11,
        LIFE_FACT.WINTER => State.ConditionDate.Month is 12 or 1 or 2,
        LIFE_FACT.COMMEMORATION => Life.Moments.Any(moment => moment.Day == State.ConditionDate && moment.Kind is not ("hobby" or "meeting")),
        _ => false
    };

    public void Meet(string? name, string? playerAddress, PREFERRED_COLOR color, bool roundEyes)
    {
        SetNames(name, playerAddress);
        PersonalLife life = Life with { MetAtUtc = Life.MetAtUtc ?? LastSimulatedAtUtc, BodyColor = color, RoundEyes = roundEyes };
        State = State with { Life = life.Note(new LifeMoment("meeting", CLOCK.GetLocalDate(life.MetAtUtc!.Value))) };
    }

    public void SetBirthday(DateOnly? birthday)
    {
        PersonalLife life = Life;
        if (life.PlayerBirthday != birthday)
        {
            State = State with { Life = life with { PlayerBirthday = birthday, Moments = life.Moments.Where(moment => moment.Kind != "birthday").ToArray() } };
            UpdateCalendar(State.ConditionDate);
        }
    }

    public bool Propose(ACTIVITY_KIND kind)
    {
        MATERIAL_KIND? tool = PersonalLife.ToolFor(kind) ?? (kind == ACTIVITY_KIND.DRAW ? MATERIAL_KIND.CRAYON : kind == ACTIVITY_KIND.GARDEN ? MATERIAL_KIND.SEED : null);
        if (tool is null || !State.Experience.Items.Any(item => item.Kind == tool))
        {
            return false;
        }
        State = State with { Life = Life with { Proposal = new HobbyProposal(kind, LastSimulatedAtUtc.AddMinutes(10)) } };
        return true;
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
        IEnumerable<DiaryEntry> milestones = Life.Moments.Where(moment => moment.Kind != "meeting").Select(moment => new DiaryEntry(moment.Day, PersonalLife.MomentName(moment)));
        return SocialInteraction.GetDiary(State.Experience, CLOCK.GetLocalDate).Concat(milestones).GroupBy(entry => entry.Day)
            .OrderByDescending(group => group.Key).Select(group => new DiaryEntry(group.Key, string.Join(" ", group.Select(entry => entry.Text)))).ToArray();
    }

    public void Pet()
    {
        Personality learned = Life.Learned;
        if (State.LastPettedAtUtc is not { } previous || CLOCK.GetLocalDate(previous) < State.ConditionDate)
        {
            learned = learned with { Sociability = Math.Min(100, learned.Sociability + 1) };
        }
        State = State with { LastPettedAtUtc = LastSimulatedAtUtc, Life = Life with { Learned = learned, Mood = CHARACTER_MOOD.PLEASED, MoodUntilUtc = LastSimulatedAtUtc.AddMinutes(1) } };
    }

    private void AdvanceExtraHobby(ACTIVITY_KIND kind, Guid itemId, TimeSpan spent, DateTimeOffset endUtc)
    {
        HobbyResult result = Life.Hobbies.FirstOrDefault(entry => entry.ItemId == itemId) ?? new HobbyResult(itemId, kind, TimeSpan.Zero, 0, null);
        long total = (result.Work + spent).Ticks;
        long required = PersonalLife.WorkRequired(kind).Ticks;
        long count = total / required;
        HobbyResult updated = result with
        {
            Work = TimeSpan.FromTicks(total % required),
            CompletedCount = (int)Math.Min(int.MaxValue, result.CompletedCount + count),
            LastCompletedAtUtc = count > 0 ? endUtc : result.LastCompletedAtUtc
        };
        ExperienceState experience = State.Experience;
        OwnedMaterial item = experience.Items.First(entry => entry.Id == itemId);
        if (experience.LastUsedItemId != itemId)
        {
            experience = experience with { LastUsedItemId = itemId };
        }
        if (item.FirstUsedAtUtc is null || count > 0)
        {
            OwnedMaterial assigned = item with { FirstUsedAtUtc = item.FirstUsedAtUtc ?? endUtc, MeaningfulUses = (int)Math.Min(int.MaxValue, item.MeaningfulUses + count) };
            experience = experience with { Items = experience.Items.Select(entry => entry.Id == itemId ? assigned : entry).ToArray() };
        }
        PersonalLife life = Life with { Hobbies = [.. Life.Hobbies.Where(entry => entry.ItemId != itemId), updated] };
        if (count > 0)
        {
            life = life.Note(new LifeMoment("hobby", CLOCK.GetLocalDate(endUtc), itemId, kind));
        }
        State = State with { Experience = experience, Life = life };
    }

    private void UpdateCalendar(DateOnly date)
    {
        PersonalLife life = Life;
        DateOnly born = CLOCK.GetLocalDate(State.BornAtUtc);
        if (date.DayNumber - born.DayNumber >= 100)
        {
            life = life.Note(new LifeMoment("hundred-days", born.AddDays(100)));
        }
        if (date.Year > born.Year && date.Month == born.Month && date.Day == born.Day)
        {
            life = life.Note(new LifeMoment("anniversary", date));
        }
        if (life.PlayerBirthday is { } birthday && date.Month == birthday.Month && date.Day == birthday.Day)
        {
            life = life.Note(new LifeMoment("birthday", date));
        }
        if (date.Month == 1 && date.Day == 1)
        {
            life = life.Note(new LifeMoment("new-year", date));
        }
        if (date.Month == 12 && date.Day == 25)
        {
            life = life.Note(new LifeMoment("winter-holiday", date));
        }
        if (!ReferenceEquals(life, Life))
        {
            State = State with { Life = life };
        }
    }

    private Guid? GetCurrentItemId()
    {
        if (IsDragging || State.Activity is not { Stage: ACTIVITY_STAGE.ACTIVE, Kind: { } kind, ProjectId: { } project })
        {
            return null;
        }
        Guid? itemId = PersonalLife.ToolFor(kind).HasValue ? project : HobbyExperience.GetItemId(State.Experience, kind, project);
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
            ACTIVITY_KIND.READ or ACTIVITY_KIND.MUSIC or ACTIVITY_KIND.GAME => FindFurnitureSpot(FURNITURE_KIND.CUSHION, space),
            ACTIVITY_KIND.CRAFT => FindFurnitureSpot(FURNITURE_KIND.DRAWING_DESK, space),
            _ => null
        };
    }

    private FurnitureSpot? FindFurnitureSpot(FURNITURE_KIND kind, LifeSpace space)
    {
        FurnitureState item = State.Furniture.First(furniture => furniture.Kind == kind);
        if (!item.IsPlaced || !space.Allows(item.Position))
        {
            return null;
        }
        WorldPoint position = item.Position;
        FurnitureLayout? layout = CONTENT.Furniture.FirstOrDefault(entry => entry.Kind == kind);
        if (layout is not null)
        {
            position = space.Area.Clamp(new WorldPoint(item.Position.X + layout.OffsetX, item.Position.Y + layout.OffsetY));
        }
        else if (kind is FURNITURE_KIND.BALL or FURNITURE_KIND.PLANTER)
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
            WorldPoint candidate = space.FindAllowedPoint(new WorldPoint(origin.X + offset.X, origin.Y + offset.Y)) ?? origin;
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
        if (gestureSeed == 0 && (kind == ACTIVITY_KIND.REST || CONTENT.Gestures.Any(item => item.Activity == kind)))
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
        if (activity.Kind is (ACTIVITY_KIND.DRAW or ACTIVITY_KIND.GARDEN) && activity.ProjectId is { } project)
        {
            experience = HobbyExperience.FinishPractice(experience, activity.Kind.Value, project, activity.HobbyWork, CLOCK.GetLocalDate(utcNow));
        }
        else if (activity.Kind is ACTIVITY_KIND.WALK or ACTIVITY_KIND.PLAY)
        {
            MATERIAL_KIND first = State.CharacterId.ToByteArray()[0] % 2 == 0 ? MATERIAL_KIND.CRAYON : MATERIAL_KIND.SEED;
            int count = experience.Items.Length;
            experience = HobbyExperience.Explore(experience, first, !_summarizingOffline || !_offlineDiscoveryRecorded, utcNow);
            if (experience.Items.Length == count && (!_summarizingOffline || !_offlineDiscoveryRecorded) &&
                experience.Items.Where(item => item.Origin == ITEM_ORIGIN.DISCOVERED).All(item => utcNow - item.AcquiredAtUtc >= TimeSpan.FromMinutes(3)))
            {
                MATERIAL_KIND[] discovery = [MATERIAL_KIND.BOOK, MATERIAL_KIND.MUSIC_BOX, MATERIAL_KIND.HANDHELD, MATERIAL_KIND.PAPER];
                MATERIAL_KIND? next = discovery.Select(item => (MATERIAL_KIND?)item).FirstOrDefault(item => !experience.Items.Any(owned => owned.Kind == item));
                if (next is { } material)
                {
                    experience = HobbyExperience.Discover(experience, material, utcNow);
                }
            }
            _offlineDiscoveryRecorded |= _summarizingOffline && experience.Items.Length > count;
        }
        PersonalLife life = activity.Kind is { } kind ? Life.RecordActivity(kind, activity.TargetFurnitureId, CLOCK.GetLocalDate(utcNow)) : Life;
        if (experience.Items.Length > State.Experience.Items.Length && life.Mood == CHARACTER_MOOD.CALM)
        {
            life = life with { Mood = CHARACTER_MOOD.CURIOUS, MoodUntilUtc = utcNow.AddMinutes(2) };
        }
        else if (activity.Kind == ACTIVITY_KIND.REST && State.DailyCondition == DAILY_CONDITION.DROWSY && life.Mood == CHARACTER_MOOD.CALM)
        {
            life = life with { Mood = CHARACTER_MOOD.DROWSY, MoodUntilUtc = utcNow.AddMinutes(3) };
        }
        State = State with { Activity = Waiting(elapsedTime), LastCompletedActivity = activity.Kind, Experience = experience, Life = life };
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
