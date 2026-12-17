namespace LittleSomeone.Core;

internal static class HobbyExperience
{
    internal static readonly TimeSpan FLOWER_CARE = TimeSpan.FromSeconds(22);
    private static readonly TimeSpan SPROUT_CARE = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan SPROUT_AGE = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan FLOWER_AGE = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan MINIMUM_PRACTICE = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RECALL_INTERVAL = TimeSpan.FromSeconds(75);

    internal static ExperienceState Give(ExperienceState state, MATERIAL_KIND kind, DateTimeOffset utcNow)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        OwnedMaterial item = new(Guid.NewGuid(), kind, ITEM_ORIGIN.GIFT, utcNow, null, 0);
        MEMORY_KIND memory = state.Memories.Any(entry => entry.Kind == MEMORY_KIND.FIRST_GIFT) ? MEMORY_KIND.GIFT : MEMORY_KIND.FIRST_GIFT;
        return AddMemory(state with { Items = [.. state.Items, item] }, memory, item.Id, null, utcNow);
    }

    internal static ExperienceState Explore(ExperienceState state, MATERIAL_KIND firstDiscovery, bool canDiscover, DateTimeOffset utcNow)
    {
        int count = Math.Min(state.ExplorationCount + 1, 3);
        state = state with { ExplorationCount = count };
        if (!canDiscover)
        {
            return state;
        }
        MATERIAL_KIND other = firstDiscovery == MATERIAL_KIND.CRAYON ? MATERIAL_KIND.SEED : MATERIAL_KIND.CRAYON;
        MATERIAL_KIND? kind = !WasDiscovered(state, firstDiscovery) ? firstDiscovery : count >= 3 && !WasDiscovered(state, other) ? other : null;
        if (kind is not { } material)
        {
            return state;
        }
        return Discover(state, material, utcNow);
    }

    internal static ExperienceState Discover(ExperienceState state, MATERIAL_KIND material, DateTimeOffset utcNow)
    {
        OwnedMaterial item = new(Guid.NewGuid(), material, ITEM_ORIGIN.DISCOVERED, utcNow, null, 0);
        return AddMemory(state with { Items = [.. state.Items, item] }, MEMORY_KIND.DISCOVERY, item.Id, null, utcNow);
    }

    internal static (ExperienceState State, Guid ProjectId) PrepareDrawing(ExperienceState state)
    {
        if (state.Drawings.FirstOrDefault(project => project.CompletedAtUtc is null) is { } unfinished)
        {
            return (state, unfinished.Id);
        }
        OwnedMaterial tool = state.Items.Where(item => item.Kind == MATERIAL_KIND.CRAYON).OrderBy(item => item.FirstUsedAtUtc.HasValue).ThenByDescending(item => item.AcquiredAtUtc).First();
        Guid? flowerId = state.FirstFlowerGoalId;
        if (flowerId.HasValue && state.Drawings.Any(project => project.FlowerId == flowerId))
        {
            flowerId = null;
        }
        DrawingProject drawing = new(Guid.NewGuid(), tool.Id, flowerId, TimeSpan.Zero, null, flowerId is null && state.Drawing.Skill >= 3);
        return (state with { Drawings = [.. state.Drawings, drawing] }, drawing.Id);
    }

    internal static (ExperienceState State, Guid ProjectId) PrepareGarden(ExperienceState state)
    {
        bool hasSeenFlower = state.FirstFlowerGoalId.HasValue;
        if (state.Plants.LastOrDefault(plant => plant.BloomedAtUtc is null || !hasSeenFlower) is { } growing)
        {
            return (state, growing.Id);
        }
        OwnedMaterial? seed = state.Items.LastOrDefault(item => item.Kind == MATERIAL_KIND.SEED && !state.Plants.Any(plant => plant.SeedId == item.Id));
        if (seed is null)
        {
            return (state, state.Plants[^1].Id);
        }
        GardenPlant newPlant = new(Guid.NewGuid(), seed.Id, TimeSpan.Zero, null, null, null, null, null);
        return (state with { Plants = [.. state.Plants, newPlant] }, newPlant.Id);
    }

    internal static (ExperienceState State, TimeSpan Worked) Work(ExperienceState state, ACTIVITY_KIND kind, Guid projectId, TimeSpan stageStart, TimeSpan stageEnd, DateTimeOffset utcNow, PREFERRED_COLOR? favoriteColor)
    {
        TimeSpan work = WorkAt(kind, stageEnd) - WorkAt(kind, stageStart);
        if (kind == ACTIVITY_KIND.DRAW && state.Drawings.FirstOrDefault(project => project.Id == projectId) is { CompletedAtUtc: null } drawing)
        {
            work = Min(work, DrawingProject.REQUIRED_WORK - drawing.Work);
            if (work <= TimeSpan.Zero)
            {
                return (state, TimeSpan.Zero);
            }
            state = MarkUsed(state, drawing.ToolId, drawing.Id, utcNow);
            TimeSpan progress = drawing.Work + work;
            DateTimeOffset? completedAt = progress == DrawingProject.REQUIRED_WORK ? utcNow : null;
            PREFERRED_COLOR? accent = completedAt.HasValue && drawing.FlowerId.HasValue ? favoriteColor : drawing.AccentColor;
            state = state with { Drawings = state.Drawings.Select(project => project.Id == projectId ? project with { Work = progress, CompletedAtUtc = completedAt, AccentColor = accent } : project).ToArray() };
            return (completedAt.HasValue ? AddMemory(state, MEMORY_KIND.DRAWING_COMPLETED, drawing.ToolId, drawing.Id, utcNow) : state, work);
        }
        if (kind == ACTIVITY_KIND.GARDEN && state.Plants.FirstOrDefault(plant => plant.Id == projectId) is { } plant)
        {
            if (work > TimeSpan.Zero)
            {
                state = MarkUsed(state, plant.SeedId, plant.Id, utcNow);
                TimeSpan care = Min(FLOWER_CARE, plant.Care + work);
                plant = plant with { Care = care, PlantedAtUtc = plant.PlantedAtUtc ?? utcNow, SproutCareAtUtc = plant.SproutCareAtUtc ?? (care >= SPROUT_CARE ? utcNow : null), BloomCareAtUtc = plant.BloomCareAtUtc ?? (care >= FLOWER_CARE ? utcNow : null) };
                state = state with { Plants = state.Plants.Select(entry => entry.Id == projectId ? plant : entry).ToArray() };
            }
            state = Grow(state, utcNow);
            GardenPlant observed = state.Plants.First(entry => entry.Id == projectId);
            if (observed.SproutedAtUtc is { } sprouted && sprouted <= utcNow && !state.Memories.Any(memory => memory.Kind == MEMORY_KIND.FIRST_SPROUT_SEEN))
            {
                state = AddMemory(state, MEMORY_KIND.FIRST_SPROUT_SEEN, observed.SeedId, observed.Id, utcNow);
            }
            if (observed.BloomedAtUtc is { } bloomed && bloomed <= utcNow && !state.Memories.Any(memory => memory.Kind == MEMORY_KIND.FIRST_FLOWER_SEEN))
            {
                state = AddMemory(state, MEMORY_KIND.FIRST_FLOWER_SEEN, observed.SeedId, observed.Id, utcNow);
            }
            return (state, work);
        }
        return (state, TimeSpan.Zero);
    }

    internal static ExperienceState Grow(ExperienceState state, DateTimeOffset utcNow)
    {
        GardenPlant[]? updated = null;
        for (int index = 0; index < state.Plants.Length; index++)
        {
            GardenPlant plant = state.Plants[index];
            if (plant.PlantedAtUtc is not { } planted || plant.BloomedAtUtc.HasValue)
            {
                continue;
            }
            DateTimeOffset? sprouted = plant.SproutedAtUtc ?? GrowthAt(planted + SPROUT_AGE, plant.SproutCareAtUtc, utcNow);
            DateTimeOffset? bloomed = GrowthAt(planted + FLOWER_AGE, plant.BloomCareAtUtc, utcNow);
            if (sprouted != plant.SproutedAtUtc || bloomed.HasValue)
            {
                updated ??= [.. state.Plants];
                updated[index] = plant with { SproutedAtUtc = sprouted, BloomedAtUtc = bloomed };
            }
        }
        return updated is null ? state : state with { Plants = updated };
    }

    internal static ExperienceState FinishPractice(ExperienceState state, ACTIVITY_KIND kind, Guid projectId, TimeSpan worked, DateOnly date)
    {
        if (worked < MINIMUM_PRACTICE || GetItemId(state, kind, projectId) is not { } itemId)
        {
            return state;
        }
        HobbyPractice practice = kind == ACTIVITY_KIND.DRAW ? state.Drawing : state.Gardening;
        bool isNewDay = practice.LastPracticeDate is null || date > practice.LastPracticeDate.Value;
        int priorToday = isNewDay ? 0 : practice.SessionsToday;
        int interest = GetInterest(practice, date) + (priorToday switch { 0 => 6, 1 => 3, < 4 => 1, _ => 0 });
        int skill = practice.Skill + (priorToday < 3 ? 1 : 0);
        practice = new HobbyPractice(Math.Min(40, interest), Math.Min(100, skill), practice.MeaningfulSessions + 1, practice.PracticeDays + (isNewDay ? 1 : 0), isNewDay ? date : practice.LastPracticeDate, Math.Min(4, priorToday + 1));
        OwnedMaterial[] items = state.Items.Select(item => item.Id == itemId ? item with { MeaningfulUses = item.MeaningfulUses + 1 } : item).ToArray();
        return kind == ACTIVITY_KIND.DRAW ? state with { Drawing = practice, Items = items } : state with { Gardening = practice, Items = items };
    }

    internal static int GetInterest(HobbyPractice practice, DateOnly date)
    {
        int days = practice.LastPracticeDate is { } last ? Math.Max(0, date.DayNumber - last.DayNumber) : 0;
        return Math.Max(0, practice.Interest - Math.Min(20, days * 2));
    }

    internal static int GetPreferenceBonus(HobbyPractice practice, DateOnly date)
    {
        int habit = practice.PracticeDays >= 2 && practice.MeaningfulSessions >= 3 ? 6 : 0;
        return Math.Min(40, GetInterest(practice, date) + habit);
    }

    internal static bool IsWorking(ACTIVITY_KIND kind, TimeSpan stageTime)
    {
        int workSeconds = kind == ACTIVITY_KIND.DRAW ? 8 : 6;
        return stageTime.Ticks % ((workSeconds + 2) * TimeSpan.TicksPerSecond) < workSeconds * TimeSpan.TicksPerSecond;
    }

    internal static Guid? GetItemId(ExperienceState state, ACTIVITY_KIND kind, Guid projectId)
    {
        return kind switch
        {
            ACTIVITY_KIND.DRAW => state.Drawings.FirstOrDefault(project => project.Id == projectId)?.ToolId,
            ACTIVITY_KIND.GARDEN => state.Plants.FirstOrDefault(plant => plant.Id == projectId)?.SeedId,
            _ => null
        };
    }

    internal static (ExperienceState State, MemoryRecall? Recall) Recall(ExperienceState state, Guid? currentItem, DateTimeOffset utcNow)
    {
        Guid? related = currentItem ?? state.LastUsedItemId;
        ExperienceMemory? memory = state.Memories.Where(entry => entry.LastRecalledAtUtc is null || utcNow - entry.LastRecalledAtUtc.Value >= RECALL_INTERVAL)
            .OrderByDescending(entry => entry.ItemId == related).ThenByDescending(entry => entry.Kind == MEMORY_KIND.FIRST_GIFT).ThenByDescending(entry => entry.OccurredAtUtc).FirstOrDefault();
        if (memory is null)
        {
            return (state, null);
        }
        ExperienceMemory recalled = memory with { LastRecalledAtUtc = utcNow, RecallCount = memory.RecallCount + 1 };
        OwnedMaterial item = state.Items.First(entry => entry.Id == memory.ItemId);
        return (state with { Memories = state.Memories.Select(entry => entry.Id == recalled.Id ? recalled : entry).ToArray() }, new MemoryRecall(recalled, item, currentItem == item.Id));
    }

    private static bool WasDiscovered(ExperienceState state, MATERIAL_KIND kind)
    {
        return state.Items.Any(item => item.Kind == kind && item.Origin == ITEM_ORIGIN.DISCOVERED);
    }

    private static ExperienceState MarkUsed(ExperienceState state, Guid itemId, Guid projectId, DateTimeOffset utcNow)
    {
        state = state with { LastUsedItemId = itemId };
        if (state.Items.First(item => item.Id == itemId).FirstUsedAtUtc.HasValue)
        {
            return state;
        }
        state = state with { Items = state.Items.Select(item => item.Id == itemId ? item with { FirstUsedAtUtc = utcNow } : item).ToArray() };
        return AddMemory(state, MEMORY_KIND.FIRST_USE, itemId, projectId, utcNow);
    }

    private static ExperienceState AddMemory(ExperienceState state, MEMORY_KIND kind, Guid itemId, Guid? projectId, DateTimeOffset utcNow)
    {
        return state with { Memories = [.. state.Memories, new ExperienceMemory(Guid.NewGuid(), kind, itemId, projectId, utcNow, null, 0)] };
    }

    private static TimeSpan WorkAt(ACTIVITY_KIND kind, TimeSpan stageTime)
    {
        long work = (kind == ACTIVITY_KIND.DRAW ? 8 : 6) * TimeSpan.TicksPerSecond;
        long cycle = work + 2 * TimeSpan.TicksPerSecond;
        return TimeSpan.FromTicks(stageTime.Ticks / cycle * work + Math.Min(stageTime.Ticks % cycle, work));
    }

    private static DateTimeOffset? GrowthAt(DateTimeOffset readyByAge, DateTimeOffset? readyByCare, DateTimeOffset utcNow)
    {
        if (readyByCare is not { } care)
        {
            return null;
        }
        DateTimeOffset ready = care > readyByAge ? care : readyByAge;
        return ready <= utcNow ? ready : null;
    }

    private static TimeSpan Min(TimeSpan first, TimeSpan second)
    {
        return first <= second ? first : second;
    }
}
